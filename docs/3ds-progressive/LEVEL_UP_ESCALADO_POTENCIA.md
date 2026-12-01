# Level Up Moves: escalar potencia según el nivel (3DS)

Opción de «Randomizar todos los Pokémon» en Level Up Moves para X/Y, Rubí Omega/Zafiro Alfa, Sol/Luna y Ultra Sol/Ultra Luna. Recupera el `OrderByPower` de pk3DS (`ReorderMovesPower`, commit `da0f1f6e`), que el motor conservaba sin usar. Nintendo DS y Espada/Escudo no la tienen: su vista no la muestra y sus motores la ignoran.

## Comportamiento

- **Desactivada (por defecto):** el orden sigue siendo completamente aleatorio. El código y la secuencia de números aleatorios son los anteriores.
- **Activada:** después de la mezcla, los movimientos ofensivos elegidos se ordenan de menor a mayor potencia efectiva, solo entre las posiciones que ya ocupaban. No se extraen números aleatorios: la misma semilla da el mismo resultado y la selección es idéntica con la opción activada o sin ella.
- No cambian el conjunto de movimientos, su número, los niveles de aprendizaje, el porcentaje STAB, las exclusiones (MO, daño fijo, Movimientos Z, Forcejeo…) ni «Comenzar con 4 movimientos» (los cuatro primeros siguen en el nivel 1 y son los ofensivos más débiles de la selección).
- **Potencia efectiva:** `Potencia × media de golpes` (`(HitMin + HitMax) / 2`, mínimo 1), como en pk3DS. A igual potencia se conserva el orden de la mezcla.
- **Movimientos de estado:** conservan la posición que les dio la mezcla, así que quedan repartidos por todos los niveles y no se acumulan al principio por tener potencia 0.
- **Daño fijo, KO directo y reflejo de daño** (Bomba Sónica, Furia Dragón, Movimiento Sísmico, Tinieblas, Psicoonda, Superdiente, Esfuerzo, Sacrificio, Furia Natural, Guillotina, Perforador, Fisura, Frío Polar, Contraataque, Manto Espejo, Repr. Metal, Venganza) y **potencia calculada en combate** (Patada Baja, Hierba Lazo, Cuerpo Pesado, Golpe Calor, Giro Bola, Bola Voltio, Retribución, Frustración, Azote, Inversión, Agarrón, Estrujón, Castigo, Poder Reserva, Chulería, As Oculto, Magnitud, Presente, Don Natural, Lanzamiento, Paliza, Escupir) se tratan como los de estado: conservan su posición sea cual sea el valor de potencia de sus datos. También un movimiento ofensivo con potencia 0 o 1 en sus datos. Los de potencia condicional con valor base real (Estallido, Salpicar, Imagen, Infortunio…) se ordenan por ese valor. Lista en `pk3DS.Core/Randomizers/LevelUpPowerScaling.cs`.
- **Datos de movimientos:** los efectivos del proyecto. El editor WPF relee la tabla de movimientos del disco antes de ordenar (balances CSV, Batch de Movimientos y ediciones incluidos). Batch usa los datos que deja el paso de movimientos, que se ejecuta antes que Level Up.
- El modo Metrónomo no cambia.

## Persistencia

| Superficie | Cómo se guarda | Sin la propiedad |
| --- | --- | --- |
| Editor WPF | casilla «Escalar potencia según el nivel» (`LevelUpRandomSettings.ScalePowerByLevel`) | desactivada |
| Historial | la entrada «Level Up Moves · Randomizar todos» registra `ActionId=level-up-moves.randomize`, `Scope=All` y todas sus opciones, entre ellas `ScalePowerByLevel` (0/1) | las entradas anteriores no registraban opciones: siguen sin reproducirse |
| Receta desde el historial / perfil | operación ordenada `editor-action` (`Module` «Level Up Moves») con `Options.ScalePowerByLevel`; se reproduce con el mismo servicio WPF y, en Batch, con la semilla derivada de la ROM | desactivada |
| Global Template original y Batch (`LegacyBatch`) | `RandSettings` → `LevelUpEditor6`/`LevelUpEditor7` → `CHK_ScalePower` (`True` o `False`) (también lo escribe el Randomizado guiado) | casilla desmarcada del formulario: desactivada |

Al combinar el historial con un Global Template cargado (receta clásica), la randomización del editor WPF se sigue declarando sin equivalente (`HistoryCoverage`): sus exclusiones no son las del formulario original y no se ejecuta con otra configuración. Una versión anterior que reciba la operación la rechaza explícitamente («no hay un editor Level Up Moves»).

## Diferencias conocidas

- Batch Gen6 (`LevelUpEditor6`) no excluye Esquema ni Relevo, que el editor WPF sí excluye; es una diferencia previa del conjunto elegido. El orden por potencia es la misma función en los dos motores. En Gen7 las exclusiones coinciden y el resultado es idéntico byte a byte con la misma semilla.

## Pruebas

`--levelup-power-only` (CI, sintética, en memoria): ver [RUNNER_PRUEBAS.md](RUNNER_PRUEBAS.md). `--visual-redesign-only` comprueba que la casilla aparece desactivada. Sin pruebas en juego.
