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

## `Fields`

Operación nueva de NdsGlobal v1: `Table` y `Edits`, con claves `registro:posición` y un byte de valor. Solo admite datos que ningún editor muestra (`NdsRecordFields`) de las tablas `PokemonStats`, `Moves`, `TrainerData` (IA), `WildPokemon` y, en Gen4, `Trades`. Rechaza cualquier otra tabla, registro o posición. En los campos que eligen un comportamiento, como el efecto de un movimiento, solo acepta valores que el juego ya usa en ese campo.

## Fuera

Batch por perfil, perfiles oficiales y deshacer por operación no están implementados en DS.
