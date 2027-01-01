# Espada y Escudo en Profile V2 — borrador de diseño (SWSH-002)

**Estado:** primera parte implementada (SWSH-009, autorizada por el propietario). Profile V2 acepta `target.platform="switch"` con la familia `SWSH` (8; `SW`, `SH`). Siguen en diseño el descriptor de capacidades (§1), las precondiciones por recurso y el deshacer por operación.

Lo implementado (`Services/Switch/SwitchProfiles.cs`):

- Un tipo `nx.<acción>` por cada acción de SwitchGlobal v1: `nx.personal.random`, `nx.data.random`, `nx.gameplay.random` y `nx.runtime.options` (aleatorios, `rng.mode: derived`, esquema `dr-seed-1`, potencial `seeded`); `nx.personal.manual`, `nx.data.manual`, `nx.learnset.manual` y `nx.world.manual` (valores fijos, potencial `exact`); `nx.runtime.remove` (determinista). Solo existen en `switch`/`SWSH`, y ningún tipo 3DS declara `switch`.
- `config.parameters` son los parámetros de la acción tal como los guarda SwitchGlobal v1. La semilla grabada se pone a 0: no pertenece al perfil.
- `nx.tables.layout` y `nx.tables.manual` (valores fijos) escriben registros enteros: `Trainers` (cabecera de 20 bytes y Pokémon de 32, en hexadecimal), `Evolutions` (72 bytes) o `Machines` (30 bytes de compatibilidad). Cada operación lleva una sola tabla y pasa las comprobaciones de su editor: niveles, especies, formas y movimientos. `layout` va antes de los sorteos y `manual` después. Las versiones anteriores las rechazan por tipo desconocido.
- `nx.world.manual` admite `Compact`: por región, `grupo|campo=valor` separados por `;`. Equivale a `Edits`, que sigue siendo lo que graba la aplicación.
- Tipos añadidos después: `nx.text.manual` (textos), `nx.tutors.random` y `nx.tutors.manual` (movimientos de los tutores), `nx.runtime.type-chart` (tabla de tipos; con semilla), `nx.runtime.trainer-bag`, `nx.runtime.trade-any`, `nx.runtime.affection` y `nx.runtime.code-tweaks` (estado completo: `EndlessCandy`, `EndlessRepel`, `EndlessCure`, `InstantText`, `FastBattles`, `PersistentItems`, `QuickCenter`, `TradesObey`, `SecretTrades` (solo textos), `SinglePurchase` y `UnlimitedItems`). `nx.data.random` admite `BadgeShop` (cinco números: medallas que pide cada grupo), `LearnPreEvolutions` (con `LearnKeepLevels`, el recordador los ofrece desde el nivel de la preevolución; la exportación añade el parche), `Guaranteed`, `ItemPool`, `Pickup` y `MoveLists`; `nx.gameplay.random`, `TeamVariants` (`Teams` y `Trainers`). Las claves nuevas solo se escriben cuando se usan; una versión anterior las rechaza.
- Conversión desde una receta: mismas acciones, mismo orden y mismos parámetros. `provenance.sourceFormat` es `swsh-global-v1`. `target.games` es la edición de la receta (su Title ID). La semilla es por ejecución, salvo que se fije una maestra.
- Ejecución: la semilla de cada operación aleatoria es `DrSeed.ForOperation(DrSeed.ForRom(maestra, 0), id)`. Los motores de 32 bits la reciben reducida con `ToSeed32` y el runtime con 63 bits, porque su configuración TOML guarda enteros con signo. La receta resultante se reproduce con `PreviewGlobal(..., keepSeeds: true)`: la misma maestra y el mismo perfil dan el mismo mod. Un perfil de una edición se rechaza en la otra (`family-incompatible`).
- Selección: `ToRecipe`, `Preview` y `Batch` aceptan un subconjunto de operaciones (un perfil oficial con sus complementos). Se valida con `ProfileV2.SelectionProblem`, y las semillas no dependen de la selección. Los perfiles oficiales están en [OFFICIAL_CATALOG.md](OFFICIAL_CATALOG.md).
- Batch por perfil: el mod `i` (desde 0) es la ROM `i` de la maestra (`DrSeed.ForRom`), como el Batch de perfiles de 3DS (P1.6). El manifiesto guarda `Profile` (identidad, `operationsSha256` y maestra) y el índice `Rom` de cada salida, y la misma maestra repite cada mod.
- Interfaz: en Global Template de Espada/Escudo, «Exportar como perfil…», «Cargar perfil…» y «Semilla maestra del perfil (dr-seed-1)». La vista previa indica la maestra usada. En Batch ROM Builder, «Cargar perfil…» y la misma semilla maestra; si está vacía, se usa una nueva y se muestra al terminar.

- Deshacer y rehacer: en el proyecto abierto, cada operación aplicada (edición, randomización, Global Template, runtime o combate sorpresa) es un paso con la instantánea del estado anterior. Se guardan los 10 últimos, y una operación nueva anula el rehacer. Los botones están en «Historial de cambios». Las sesiones aisladas de vista previa, Global Template y Batch no guardan pasos.

Lo que sigue es el diseño original.

Este documento fija cómo se describirán las capacidades de Espada/Escudo y cómo encajarán en Profile V2, History V3 y `dr-seed-1` sin tocar los formatos 3DS existentes.

## 1. Descriptor de capacidades NX

Hoy `SwordShieldIdentity` separa edición (Title ID) y revisión (Build ID del NSO; solo `1.3.2` es editable). El descriptor añade, por edición y revisión, el estado de cada área sin inferirlo de la navegación:

| Campo | Valores | Uso |
| --- | --- | --- |
| `edition` | `SW`, `SH` | Juego del documento (`target.games`). |
| `revision` | Build ID completo; `1.3.2` si coincide con el fijado | Solo las revisiones fijadas exportan. |
| `areas[].id` | `personal`, `learnsets`, `evolutions`, `trainers`, `encounters`, `statics`, `gifts`, `shops`, `field-items`, `field-tms`, `raids`, `runtime`… | Una entrada por área editable. |
| `areas[].state` | `present` < `readable` < `editable` < `exportable` < `accredited` | Cada nivel exige el anterior. `accredited` = probado en juego. |
| `areas[].dlc` | `base`, `isle-of-armor`, `crown-tundra` | Los DLC quedan bloqueados (`present` como máximo) hasta su propio censo. |

El descriptor se calcula a partir de la identidad y de los recursos presentes, y se guarda junto a cada salida. No se escribe en el contenedor del juego.

## 2. Profile V2

| Elemento | 3DS (hoy) | Switch (propuesta) |
| --- | --- | --- |
| `target.platform` | `3ds` | `switch` |
| `target.family` | `XY`, `ORAS`, `SM`, `USUM` | `SWSH` |
| `target.generation` | 6, 7 | 8 |
| `target.games` | `X`, `Y`, `OR`… | `SW`, `SH` |
| Tipos de operación | `OperationTypeRegistry` con `Platforms=["3ds"]` | Tipos nuevos con prefijo `nx.` (por ejemplo `nx.personal.randomize`, `nx.field-tms.randomize`); ningún tipo 3DS declara `switch`. |
| Referencias de precondición | `RomFS/…`, `ExeFS/…` con rango | `romfs/<ruta>` y `exefs/main` del juego base, con huella del recurso original y, cuando aplique, posición lógica (registro, campo) en vez de offset físico. |
| Ejecución | `ProfileRunner` sobre `GameProjectSession` | Un adaptador de contexto NX (archivos, staging del overlay, commit) con ejecutores NX propios. Una sesión NX nunca pasa por una sesión CTR. |
| Salida | Proyecto extraído | Mod por Title ID con staging de contenedores completos. Sin NSP/XCI ni reconstrucción. |

Reglas:

- Un ejecutor NX reutiliza la operación única de `SwordShieldProject` (propuesta, cambios, metadatos). No duplica el sorteo.
- `requires` admite `capability:<área>`, que el plan valida contra el descriptor. Un área por debajo de `editable` rechaza el plan con `capability-missing`.
- Las operaciones del runtime (`runtime.options`, `runtime.remove`) se registran como operaciones de configuración. No se aplican a la SD: instalar sigue siendo una acción aparte y explícita.

## 3. Semillas y History V3

- Cada operación NX deriva su semilla con `dr-seed-1` y un dominio propio (`nx.<tipo>`), igual que las de 3DS. `SwitchSeed.New32/New64` deja de ser la fuente cuando se ejecuta un perfil.
- History V3 registra cada aplicación NX como una operación con sus parámetros efectivos y la huella de entrada y de salida del overlay.
- Deshacer y rehacer por operación necesitan límites de transacción sobre el overlay. Se diseñan en SWSH-009 y no se prometen antes.

## 4. Puente desde SwitchGlobal v1

`SwitchGlobal` v1 sigue siendo un contrato propio y no se renombra. La conversión a Profile V2, cuando exista:

- conserva el orden de las acciones del diario, sus repeticiones y los campos desconocidos;
- declara la reproducción como `per-run`, porque `Replay` renueva las semillas (`personal.random`, `gameplay.random`, `runtime.options`) y el orden por fases de `CaptureGlobal` no es el orden de aplicación original;
- marca la cobertura `partial` cuando una acción no tiene ejecutor NX.

Una receta convertida nunca se presenta como reproducción exacta.

## 5. Fuera de este diseño

- Implementar el código (SWSH-009, con autorización).
- Perfiles oficiales de Espada/Escudo (SWSH-010).
- Los DLC y el intercambio TRADE, que siguen bloqueados.
- Los cambios al esquema DGD y al consumidor del Tracker.
