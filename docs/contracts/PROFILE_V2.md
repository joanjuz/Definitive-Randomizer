# Profile V2 (`definitive-randomizer-profile`, versión 2)

Contrato del perfil unificado. El perfil será la fuente principal de configuración. Describe operaciones ordenadas con su configuración efectiva. No es un sistema paralelo al historial: reutiliza los tipos, identidades y semillas de la [extensión V3 del historial](../3ds-progressive/HISTORIAL_EXTENSION_V3.md) y de [dr-seed-1](../3ds-progressive/SEMILLAS_DR_SEED_1.md).

**Estado (P1.4-A):** solo la infraestructura (modelo, lectura y escritura estrictas, validación, integridad y registro de tipos). Todavía no existen los conversores desde Global Template v1 o Profile v1, la creación desde el historial ni los ejecutores. Global Template, Profile V1 y Batch no cambian. Código: `ProfileV2.cs` y `ProfileV2Registry.cs` (`3DS.Progressive.App/Services`). Pruebas: `--profile-v2-only`.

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
| `seed` | `scheme` (`dr-seed-1`), `policy` (`fixed` o `per-run`) y `master`, solo si es `fixed`. |
| `operations` | Lista ordenada, no vacía. Ver abajo. |
| `embedded` | Mapa SHA-256 → `{ mediaType, text }`. |
| `coverage` | `level` (`complete` o `partial`) y `omitted` (`[{ what, reason }]`). |
| `reproduction` | `potential`: la mínima de las operaciones. |
| `provenance` | `sourceFormat` (`profile-v2`, `history-v3`, `gt-v1` o `profile-v1`), `sourceSha256` opcional y `duplicatedFrom` opcional. |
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
- `xy-v1` está reservado para importar templates X/Y (P1.4-B). En esta versión se rechaza con un diagnóstico propio.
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

**`legacy-engine-block`.** Configuración cerrada:

- `engine: "global-template-v1"`;
- `actions` (únicas, por la limitación del motor);
- `randSettings`;
- `masterBatches`;
- `rngSemantics: "legacy-shared-stream"`.

Representa una receta antigua con su flujo RNG compartido. El conversor y el ejecutor llegan en P1.4-B y P1.4-C.

## Canonicalización e integridad

- La codificación `drc-json-1` es la de `HistoryCanonical`. No depende del orden de las propiedades, la sangría ni el escape de las cadenas. El orden de los arrays sí cuenta, y los números conservan su texto literal (`10` ≠ `10.0`). Se aplica al modelo, así que una propiedad opcional ausente y una explícitamente nula son el mismo documento.
- `fingerprint`: la operación sin `fingerprint`.
- `operationsSha256`: el array de operaciones con sus huellas. Cambia si se altera o se mueve una operación.
- `documentSha256`: el documento sin `integrity`, que es la única propiedad que contiene estas huellas.
- Los contenidos incorporados se verifican por su clave (SHA-256 del texto UTF-8).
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
- **Contenidos incorporados:** solo `text/csv` y `application/json`.
- **Configuración**, en cualquier nivel:
  - las claves `contentBase64`, `bytes`, `blob`, `restoreBlob`, `originalBytes`, `projectRoot`, `romPath`, `outputPath` y `fullPath` se rechazan;
  - las claves `path`, `file`, `filePath` y `sourcePath` solo admiten rutas relativas, sin unidad, raíz, `~` ni `..`.
- **Precondiciones** `record` y `file`: solo admiten rutas relativas.
- El texto libre (descripción, notas) no se rechaza aunque parezca una ruta.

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
