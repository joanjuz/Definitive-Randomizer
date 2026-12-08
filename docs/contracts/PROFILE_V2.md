# Profile V2 (`definitive-randomizer-profile`, versión 2)

Contrato del perfil unificado. El perfil será la fuente principal de configuración. Describe operaciones ordenadas con su configuración efectiva. No es un sistema paralelo al historial: reutiliza los tipos, identidades y semillas de la [extensión V3 del historial](../3ds-progressive/HISTORIAL_EXTENSION_V3.md) y de [dr-seed-1](../3ds-progressive/SEMILLAS_DR_SEED_1.md).

**Estado (P1.4-B):** infraestructura (P1.4-A: modelo, lectura y escritura estrictas, validación, integridad y registro de tipos) y conversores documentales desde Global Template v1 y Profile V1, con la exportación de compatibilidad a Global Template v1 (ver «Formatos anteriores»). Todavía no existen la creación desde el historial ni los ejecutores. Global Template, Profile V1 y Batch no cambian. Código: `ProfileV2.cs`, `ProfileV2Registry.cs` y `ProfileV2Conversion.cs` (`3DS.Progressive.App/Services`). Pruebas: `--profile-v2-only` y `--profile-v2-conversion-only`.

## Documento

Archivo `*.drprofile.json`, UTF-8 (se admite BOM), de 4 MiB como máximo. Propiedades en camelCase. Todas son obligatorias salvo las marcadas como opcionales.

| Propiedad | Contenido |
| --- | --- |
| `format`, `version` | `definitive-randomizer-profile` y `2`. Para la versión 1 se usa su conversor (P1.4-B), no este lector. |
| `id` | Identidad del perfil (GUID en minúsculas, formato `D`). |
| `name`, `author`, `description` | 1–120, 0–80 y 0–2000 caracteres, sin caracteres de control (la descripción admite saltos de línea). |
| `createdUtc`, `modifiedUtc` | `yyyy-MM-ddTHH:mm:ssZ`. La modificación no puede ser anterior a la creación. |
| `generator` | `name`, `version` y `commit` opcional (de 7 a 40 caracteres hexadecimales en minúsculas). |
| `target` | `platform`, `family`, `generation` y `games`. En esta versión: `3ds` con XY (6; X, Y), ORAS (6; OR, AS), SM (7; S, M) y USUM (7; US, UM). `games` no vacío, sin repetir y en ese orden. El modelo no depende de la plataforma, pero DS y Switch no se declaran admitidas. |
| `compatibility` | `minApp` y `algorithms`: el mapa tipo → versión de algoritmo más alta usada. Se calcula a partir de las operaciones. |
| `seed` | `scheme` (`dr-seed-1`; `xy-v1` o `legacy-int32` en una receta convertida), `policy` (`fixed` o `per-run`) y `master`, solo si es `fixed`. |
| `operations` | Lista ordenada, no vacía. Ver abajo. |
| `embedded` | Mapa SHA-256 → `{ mediaType, text, encoding? }`. Ver «Contenidos incorporados». |
| `coverage` | `level` (`complete` o `partial`) y `omitted` (`[{ what, reason }]`). |
| `reproduction` | `potential`: la mínima de las operaciones. |
| `provenance` | `sourceFormat` (`profile-v2`, `history-v3`, `gt-v1` o `profile-v1`), `sourceSha256`, `duplicatedFrom`, `sourceGenerator` (hasta 160 caracteres) y `sourceCreatedUtc` (hasta 40), todos opcionales. Los dos últimos conservan, tal cual, lo que declaraba el formato convertido. |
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
- `shared`: la operación consume el flujo compartido heredado de una receta convertida (ver «Formatos anteriores»). No tiene semilla propia.
- `xy-v1` y `legacy-int32` como esquema del perfil describen ese flujo heredado. Un perfil con uno de ellos solo admite operaciones heredadas con `rng.mode` `shared` o `none`; un perfil `dr-seed-1` nunca usa `shared`. Los dos mundos no se mezclan en un documento.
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
3. ¿Tiene ejecutor? Ningún tipo lo tiene todavía.
4. ¿Cuál es su reproducción potencial?
5. ¿Está verificada? Un documento nunca lo acredita.

Las restricciones de orden y los conflictos entre tipos están vacíos hasta que cada ejecutor los acredite con su prueba. El registro no declara dependencias obligatorias entre tipos. Los modos CRO/CRR se admiten en `record.edit`, `shops.*`, `tutors.*`, `patch.player-level-caps` y `legacy-engine-block`. Si falta `cro`, se aplica la semántica de INTEG-CRO-04 (sin marcador, modo heredado); se ejecutará en P1.4-D.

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

**Tipos heredados.** Solo existen en perfiles. Configuración cerrada; `engine` es siempre `"global-template-v1"`. Ninguno tiene ejecutor (P1.4-C) y su reproducción máxima es `seeded`.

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

## Canonicalización e integridad

- La codificación `drc-json-1` es la de `HistoryCanonical`. No depende del orden de las propiedades, la sangría ni el escape de las cadenas. El orden de los arrays sí cuenta, y los números conservan su texto literal (`10` ≠ `10.0`). Se aplica al modelo, así que una propiedad opcional ausente y una explícitamente nula son el mismo documento.
- `fingerprint`: la operación sin `fingerprint`.
- `operationsSha256`: el array de operaciones con sus huellas. Cambia si se altera o se mueve una operación.
- `documentSha256`: el documento sin `integrity`, que es la única propiedad que contiene estas huellas.
- Los contenidos incorporados se verifican por su clave (SHA-256 de sus bytes).
- Las huellas se escriben en hexadecimal en mayúsculas. Se rechaza cualquier otra grafía.
- El lector recalcula todas las huellas y valores derivados y rechaza el documento si no coinciden. Nunca repara.
- Un cambio de codificación exige otra etiqueta.

## Lectura estricta

Se rechazan:

- las propiedades desconocidas en cualquier objeto del sobre;
- las propiedades JSON repetidas, también con otra capitalización, que cuenta como desconocida;
- los tipos JSON incorrectos y los obligatorios ausentes o nulos;
- las identidades repetidas;
- los formatos o versiones distintos;
- los tipos o algoritmos desconocidos;
- las estructuras ambiguas: `explicit` sin semilla, semilla en `none` o `derived`, `partial` sin omisiones, `complete` con omisiones o `cro` en un tipo que no lo admite.

`config` sigue el esquema de su tipo:

- **Abierto** (los tipos del historial hasta que sus conversores lo cierren): conserva literalmente las claves desconocidas, que forman parte de la huella.
- **Cerrado** (`legacy-engine-block`): rechaza las claves no declaradas.

Por encima de 4 MiB, la lectura se rechaza antes de interpretar el documento. La escritura también se rechaza y nombra las tres partes más grandes. Nunca se retira nada.

## Portabilidad

El perfil no transporta ROM, archivos extraídos, tablas resultantes, recursos, textos del juego, blobs de restauración ni rutas locales. La comprobación sigue el esquema, no busca texto:

- **Tipos no portables:** se rechazan `text.*`, `garc.shuffle`, `resource.replace`, `local.restore`, `map.restore` y `patch.cro-recipes`. `global-template.apply` entra como `legacy-engine-block`.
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
- **Solo operaciones** (sin acciones del motor): no hay bloque. El resto de la receta debe ser el marco vacío. Si configura algo más (`RandSettings`, `Trainer`, nodos nativos, assets…), se rechaza (`legacy-settings-without-actions`) en lugar de perderlo. `SavedUtc`, `ActionCoverageVersion`, `PartialSnapshot` y `HistoryCoverage` se mencionan en las notas.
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
| Consultar las cinco respuestas de una operación | `ProfileV2.Status` |
| Comprobar una selección parcial (conflictos y dependencias obligatorias) | `ProfileV2.SelectionProblem` |
| Obtener la aplicación en el historial | `ProfileV2.Application` |

Ninguna de estas funciones abre ni modifica un proyecto.
