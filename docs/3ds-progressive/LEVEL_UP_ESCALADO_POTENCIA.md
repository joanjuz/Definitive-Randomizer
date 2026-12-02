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
| Historial | la entrada «Level Up Moves · Randomizar todos» registra `ActionId=level-up-moves.randomize`, `Scope=All` y todas sus opciones, entre ellas `ScalePowerByLevel` (0/1) y `ExcludedMoves` (lista efectiva de exclusiones) | las entradas anteriores no registraban opciones: siguen sin reproducirse |
| Receta desde el historial / perfil | operación ordenada `editor-action` (`Module` «Level Up Moves») con `Options.ScalePowerByLevel` y `Exclusions` (la lista registrada; sin ella, la del editor, con la misma secuencia aleatoria); se reproduce con el mismo servicio WPF y, en Batch, con la semilla derivada de la ROM | desactivada |
| Global Template original y Batch (`LegacyBatch`) | `RandSettings` → `LevelUpEditor6`/`LevelUpEditor7` → `CHK_ScalePower` (`True` o `False`) (también lo escribe el Randomizado guiado) | casilla desmarcada del formulario: desactivada |

Al combinar el historial con un Global Template cargado (receta clásica), la randomización del editor WPF se sigue declarando sin equivalente (`HistoryCoverage`) y no se ejecuta con otra configuración (ver «Deuda técnica»). Una versión anterior que reciba la operación la rechaza explícitamente («no hay un editor Level Up Moves»).

## Diferencias conocidas

- Una randomización hecha en el editor y reproducida desde el historial (también en Batch) conserva sus exclusiones efectivas, Esquema y Relevo incluidos en Gen6: la operación lleva la lista y la reproducción la aplica tal cual.
- Las recetas originales con `RandSettings` (`LevelUpEditor6`) conservan la lista de su formulario, que en Gen6 no excluye Esquema ni Relevo; no se cambia para no alterar sus resultados ni su secuencia aleatoria. El orden por potencia es la misma función en los dos motores. En Gen7 las listas coinciden y el resultado es idéntico byte a byte con la misma semilla.
- La lista de exclusiones solo contiene movimientos que existen en el juego: en X/Y y Rubí Omega/Zafiro Alfa (617 movimientos) se omiten Fuerza Lunar hiperespacial y los Movimientos Z, que son de Gen7. Sin este filtro la randomización guiada de Level Up fallaba con «Las exclusiones contienen un movimiento inexistente» en esos juegos.

## Deuda técnica: historial combinado con un Global Template cargado

Incorporar la randomización del editor a una receta clásica no se hace por una incompatibilidad estructural, compartida con todas las operaciones ordenadas del historial (Batch de Movimientos/Pokémon y randomizaciones de editores, que P1 tampoco incorpora en ese caso):

- La receta clásica no tiene secuencia: ejecuta primero todas las acciones del template cargado y después las operaciones. Ese template no ocupa ninguna posición en el historial, así que no se puede saber si la randomización de Level Up iba antes o después de sus acciones.
- Varias acciones leen los learnsets (`tms.sanity`, `move-tutors.sanity`, movimientos de entrenadores y estáticos) o los reescriben (`level-up-moves.*`). Ejecutar la operación al final cambiaría el resultado respecto al proyecto.
- Convertirla en la acción `level-up-moves.randomize` la configuraría con las `RandSettings` del template (otras opciones y, en Gen6, otras exclusiones).

Solución prevista: dar posición a la base cargada en `RecipeSequence` (paso de acciones explícito) o reconstruir la receta desde el historial. Hasta entonces, la receta creada solo desde el historial reproduce la randomización con sus opciones exactas.

## Pruebas

`--levelup-power-only` (CI, sintética, en memoria): ver [RUNNER_PRUEBAS.md](RUNNER_PRUEBAS.md). `--visual-redesign-only` comprueba que la casilla aparece desactivada. Sin pruebas en juego.

## Aprendizajes de uno o pocos movimientos

`MoveRandomizer.GetRandomLearnset` (compartido por el editor, Batch y LegacyBatch) exigía `rDMGCount` ataques (2 por defecto) aunque el aprendizaje tuviera menos movimientos. Con un solo movimiento (Ditto) el requisito era imposible: tras 667 intentos devolvía el último sorteo **sin validar**, que podía ser un movimiento excluido (por ejemplo, Cascada en Gen6). Ahora:

- El mínimo de ataques se adapta al tamaño: `min(rDMGCount, movimientos)`.
- El resultado siempre respeta las exclusiones. Si los intentos aleatorios se agotan, se construye un conjunto válido con los movimientos permitidos; si no existe ninguno, se informa con `InvalidOperationException`.
- No se modifica a ninguna especie en concreto ni la selección de movimientos de entrenadores (`GetRandomMoveset` y `rDMGCount` no cambian fuera del aprendizaje).

**Ruta alternativa y STAB:** el conjunto construido al agotarse los intentos respeta la proporción STAB configurada cuando existe una combinación viable (primero ataques STAB, luego otros movimientos STAB). Si hay menos movimientos STAB permitidos de los pedidos, o el mínimo de ataques no deja hueco, se usan los que caben y el resto se sortea libremente: el STAB es una preferencia y nunca invalida un conjunto. Los requisitos obligatorios son las exclusiones, no repetir movimientos y el mínimo de ataques; si no se pueden cumplir, se informa del conflicto con `InvalidOperationException`.

**Secuencia aleatoria:** los aprendizajes de dos o más movimientos que ya daban un resultado válido usan exactamente los mismos sorteos. Los de un solo movimiento consumen menos números aleatorios que antes, de modo que, en una receta o semilla anterior, los aprendizajes y las acciones posteriores que comparten el generador (otros aprendizajes, entrenadores…) pueden diferir al reproducirla con la nueva versión. Las ROM ya generadas no cambian.

