# Nintendo DS en Profile V2

[Profile V2](PROFILE_V2.md) acepta `target.platform="nds"` con una familia por juego: `D`, `PT` y `HG` (generación 4), `B`, `W` y `W2` (generación 5). `target.games` es ese mismo juego: las tablas y los scripts no se trasladan entre juegos. Lo implementa `Services/Nds/NdsProfiles.cs`.

## Operaciones

Hay un tipo por cada `Kind` de `DefinitiveRandomizer.NdsGlobal` v1. `config.parameters` es la operación tal como la guarda esa receta.

| Tipo | `Kind` | Sorteo |
| --- | --- | --- |
| `nds.species`, `nds.trainers`, `nds.data`, `nds.tweaks` | `Species`, `Trainers`, `Data`, `Tweaks` | `derived`, `dr-seed-1` |
| `nds.edit`, `nds.trainer-edit`, `nds.learnset`, `nds.fields` | `Edit`, `TrainerEdit1`, `Learnset`, `Fields` | ninguno |

- **Desde una receta** (el historial o un análisis): mismas operaciones, orden y opciones. La semilla grabada se pone a 0 y cada ejecución usa una nueva, salvo que se fije la maestra. `provenance.sourceFormat` es `nds-global-v1`.
- **Ejecución**: la semilla de cada operación aleatoria es `DrSeed.ForOperation(DrSeed.ForRom(maestra, 0), id)` reducida con `ToSeed32`. El mismo perfil con la misma maestra da la misma ROM.
- **Plan**: se ejecuta sobre un gemelo del proyecto, que no cambia. El plan caduca si el proyecto cambia después.
- Las versiones anteriores rechazan la plataforma y los tipos `nds.*` como desconocidos.

- **Opciones nuevas**: se guardan solo si no tienen su valor por defecto. Un perfil anterior conserva sus bytes, su huella y su resultado.

- **Ajustes con código propio** (`Tweaks`; ver [MECANICAS_POR_JUEGO.md](../3ds-progressive/MECANICAS_POR_JUEGO.md)). Una clave que el juego no admite bloquea la operación:

| Clave | Gen4 | Gen5 | Valor |
| --- | --- | --- | --- |
| `ExperiencePercent` | sí | sí | porcentaje, 10–600 (0 = el del juego) |
| `PlayerLevelCaps` | sí | sí | nueve niveles separados por comas |
| `PersistentItems`, `EndlessCandy`, `EndlessRepel`, `EndlessCure` | sí | sí | sí o no |
| `ShinyRolls` | sí | sí | tiradas por Pokémon (salvajes en Gen5) |
| `RememberMoves`, `RenameInMenu` | sí | sí | objeto clave en Gen4, enfermera en Gen5 |
| `ChangeNature` | no | sí | la enfermera cambia la naturaleza; en Gen4 es la menta de `BadgeShop` |
| `SeveralCandies` | sí | no | el juego ya lo hace en Gen5 |
| `BadgeShop` | cuatro números | tres números | medallas que pide cada grupo; −1 no lo vende |
| `SinglePurchase`, `UnlimitedItems` | sí | sí | compra única y objetos sin límite, separados por comas (`0`, ninguno) |
| `SwitchChanges` | `QuickCenter`, `NoTrainerBag`, `TradesObey`, `SecretTrades` | `QuickCenter`, `NoTrainerBag`, `TradesObey`, `SecretTrades` | lista de nombres |

- **Otras claves nuevas**: `TradeAnyPokemon`, `TypeChart` y `ChartCells` en los ajustes; `TeamVariants` en los entrenadores (2 a 4 equipos) y `número:Teams` en sus ediciones; `LearnPreEvolutions` (con `LearnKeepLevels`, el recordador los ofrece desde el nivel de la preevolución; cambia también el ARM9 o un overlay) e `ItemPool` en los datos.
- **Textos**: `nds.text` guarda por archivo solo las líneas cambiadas. BDSP usa `bdsp.text`.

## `Fields`

Operación nueva de NdsGlobal v1: `Table` y `Edits`, con claves `registro:posición` y un byte de valor. Solo admite datos que ningún editor muestra (`NdsRecordFields`) de las tablas `PokemonStats`, `Moves`, `TrainerData` (IA), `WildPokemon` y, en Gen4, `Trades`. Rechaza cualquier otra tabla, registro o posición. En los campos que eligen un comportamiento, como el efecto de un movimiento, solo acepta valores que el juego ya usa en ese campo.

## Batch por perfil

`NdsProfiles.Batch` genera de 1 a 20 ROM desde la ROM abierta, no desde la sesión. La ROM *i* (desde 0) usa `DrSeed.ForRom(maestra, i)`, así que la primera es la misma que da la página «Perfiles» con esa maestra. Un Global Template sin perfil sigue como antes: cada ROM sortea semillas nuevas.

Junto a las ROM se escribe `<nombre>-lote.json` (`DefinitiveRandomizer.NdsBatch` v1): perfil y huella de sus operaciones, operaciones elegidas y complementos si es oficial, maestra, y el SHA-256 y los niveles de los jefes de cada ROM. No contiene rutas. No se reemplaza ningún archivo.

## Niveles de los jefes

El plan y el informe del lote dan el nivel más alto de cada líder, del Alto Mando y del Campeón (`NdsProfiles.LevelGuide`), según la cronología del juego. En un romhack con otros jefes no se muestra.

## Diamante Brillante y Perla Reluciente

Comparten el motor de DS, así que sus operaciones tienen la misma forma con el prefijo `bdsp.` en lugar de `nds.` y sin `Fields`. Añaden `Maps` y los nombres `InstantText`, entre otros, en `SwitchChanges`. Se diferencian en el destino: plataforma `switch`, familia `BDSP`, generación 8 y juegos `BD` y `SP`. Un perfil sirve para los dos porque sus secciones tienen los mismos lugares, y nunca se aplica a Diamante y Perla de DS. El origen de la receta es `bdsp-global-v1`.

## Fuera

Deshacer por operación no está implementado en DS.
