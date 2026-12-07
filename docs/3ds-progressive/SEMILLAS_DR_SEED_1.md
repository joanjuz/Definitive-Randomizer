# Semillas `dr-seed-1`

Motor de semillas del sistema de perfiles. Define cómo se obtienen, reducen, aíslan y registran las semillas, y cómo lo usan las randomizaciones principales de los editores 3DS (ver «Integración en los editores 3DS»). No cambia ningún algoritmo de randomización.

Código: `pk3DS.Core/Randomizers/DrSeed.cs`, `pk3DS.Core/Randomizers/RngScope.cs`, `3DS.Progressive.App/Services/HistoryRng.cs` y `3DS.Progressive.App/Services/OperationSeeds.cs`. Pruebas: `--seed-only` y `--seed-integration-only` ([RUNNER_PRUEBAS.md](RUNNER_PRUEBAS.md)).

## Semilla maestra

- Entero sin signo de 64 bits (`UInt64`), de 0 a 18446744073709551615.
- Se serializa siempre como texto decimal canónico: sin signo, sin ceros a la izquierda ni separadores. Nunca como número JSON.
- Solo la capa de aplicación (editor, perfil, Batch) crea semillas nuevas (`DrSeed.NewMaster`, generador criptográfico). Los servicios únicamente las consumen.

## Derivación

```
Derive(padre, dominio, clave) = UInt64 little-endian de los 8 primeros bytes de
  SHA-256(UTF-8("dr-seed-1" ‖ 0x00 ‖ dominio ‖ 0x00 ‖ decimal(padre) ‖ 0x00 ‖ clave))
```

| Paso | Fórmula |
|---|---|
| ROM `i` de una ejecución | `S_rom = maestra` si `i = 0`; si no, `Derive(maestra, "rom", i)` |
| Operación | `s_op = Derive(S_rom, "op", OperationId)` con el GUID en formato `D` |
| Flujo interno | `Derive(s_op, "stream", nombre)` |

- Cada valor depende solo de su semilla padre y de una clave estable: nunca de posiciones, contadores, reloj, `GetHashCode` ni del proceso. Insertar, eliminar o reordenar operaciones no altera las semillas de las demás.
- Dominios y claves no pueden estar vacíos, contener U+0000 ni ser UTF-16 inválido.
- Cualquier cambio en un paso constituye un esquema nuevo (`dr-seed-2`). Los vectores fijos de `--seed-only` congelan `dr-seed-1`.

## Adaptador para los motores actuales

Los motores existentes usan `System.Random(int)`. `DrSeed.ToSeed32` reduce la semilla efectiva a `(s ^ (s >> 32)) & 0x7FFFFFFF`: siempre no negativa y válida para el replay de X/Y. Muchas semillas de 64 bits comparten cada valor, por lo que identidades distintas no garantizan generadores distintos. El generador registrado es `system-random-int32-v1`.

## Esquemas en el historial

| Esquema | Uso | Semilla |
|---|---|---|
| `legacy-int32` | Operaciones y recetas actuales | Cualquier `int`, negativas incluidas; sin maestra ni flujos |
| `dr-seed-1` | Operaciones del esquema nuevo | Maestra, ROM, clave de operación, efectiva, reducción y flujos usados |

`RngContext` (Historial V3) se crea con `ForOperation` (derivada, clave = identidad de la operación), `Reproduce` (explícita: reutiliza maestra, ROM y clave de un registro bajo otra identidad) o `Legacy`. Al validar un registro se recalcula toda la cadena: una semilla que no se deriva de su maestra y claves se rechaza. Una semilla derivada cuya clave no es la identidad de su operación también se rechaza. Las entradas antiguas no reciben semilla.

## Aislamiento con `RngScope`

- `RngScope.Enter(seed)`: operación del esquema nuevo. Instala `new Random(seed)` en `Util.Rand` y estados estáticos canónicos.
- `RngScope.EnterLegacyBlock(seed)`: bloque heredado. Mismo generador que `Util.ReseedRand` (cualquier `int`) y copia de los estados estáticos exteriores, conservando el flujo compartido de las recetas antiguas sin filtrarlo al exterior.
- Al terminar (también tras una excepción) restaura el generador y los estados exteriores como objetos originales, sin resembrarlos. Los ámbitos se anidan en un hilo. Cerrar uno exterior cierra antes los interiores. Debe cerrarse en el hilo que lo abrió.
- Si un estado no puede restaurarse, se restauran igualmente los demás, el ámbito (y los interiores que cierre) termina y se informa con una `AggregateException`. Un fallo al preparar un estado deshace los ya preparados.
- Concurrencia: otro hilo espera a que termine el ámbito más exterior del primero. `RngScope.Exclusive()` protege código que todavía resiembra `Util.Rand` por su cuenta; solo el hilo que lo obtuvo puede liberarlo.
- Estados estáticos registrados: `MoveRandomizer.FirstMoveSequence`. Nuevos estados mediante `RngScope.Register`, con nombre único.
- Los motores que capturan `Util.Rand` al construirse (por ejemplo `PersonalRandomizer`) deben construirse dentro del ámbito.

## Integración en los editores 3DS

Alcance: Pokémon (Personal), movimientos, evoluciones (motor original y ajustes personalizados), movimientos huevo, Level Up, entrenadores y encuentros salvajes de X/Y, ORAS, Sol/Luna y Ultra Sol/Ultra Luna.

- **Creación.** `OperationSeeds` es el único punto de la capa de aplicación que crea la semilla de una acción directa del editor: maestra nueva (`DrSeed.NewMaster`) e identidad de operación nueva, antes de sortear nada.
  - Los editores de registros la crean en su `Preview` público.
  - Las herramientas «Randomizar Pokémon» y «Randomizar movimientos» la crean en la vista que las configura.
  - Level Up la crea en su vista.
- **Consumo.** Los servicios reciben el `RngContext` y no crean semillas. El motor recibe `Seed32` y se construye y ejecuta dentro de `RngContext.Scope()`, también los que capturan `Util.Rand` al construirse (`PersonalRandomizer`) o los que corren en su propio hilo (entrenadores, donde el ámbito se abre en ese hilo).
- **Congelación.** La semilla, la configuración y la propuesta quedan fijadas en la vista previa. Aplicar escribe esa propuesta; no vuelve a sortear.
- **Registro.** Historial V3 guarda lo que el contexto usó:
  - esquema `dr-seed-1`, maestra, semilla de la ROM, clave de operación, semilla efectiva, `Seed32` y aislamiento `scoped`;
  - la identidad de la operación registrada es la clave de derivación;
  - la aplicación guarda la maestra;
  - estas randomizaciones no derivan flujos internos, así que no registran ninguno.

  El diario sigue sin semilla.
- **Operaciones sin cambios.** Se registran con su semilla, como cualquier otra.
- **Reproducción explícita.** `RngContext.Reproduce` de un registro vuelve a dar la misma semilla bajo otra identidad (modo `explicit`).

### Rutas heredadas

- Las reproducciones de recetas, plantillas, perfiles y Batch (captura suprimida) siguen creando su semilla `legacy-int32` y conservan su flujo compartido de `Util.Rand` y de los estados estáticos. No son operaciones nuevas del editor.
- Los puntos de entrada con semilla `int` explícita (`PreviewMoves`/`PreviewPersonal` con `BatchSettings.Seed`, `Preview(…, int)`, `PrepareSeededRandomization(…, int)`) conservan el esquema `legacy-int32`, también con semillas negativas.
- Las entradas antiguas del historial no reciben semillas.
- Los editores secundarios mantienen su semilla `legacy-int32` hasta su propia integración.

### Concurrencia

`Util.Rand` es único en el proceso, así que una ruta que vuelva a sembrarlo mientras otro hilo trabaja en su ámbito cambiaría el generador de ese ámbito.

- **Rutas heredadas:** en Pokémon, evoluciones, movimientos huevo, Level Up (también en su receta) y entrenadores retienen el generador con `RngScope.Exclusive` mientras siembran y sortean. Así esperan a los ámbitos abiertos en lugar de reemplazar su generador, y conservan su semilla y su secuencia.
- **Rutas con generador local:** las heredadas de movimientos y encuentros salvajes no comparten estado y no lo necesitan.
- **Orden de adquisición:** primero el generador (ámbito o `Exclusive`) y después los cerrojos propios del servicio (`RandomGate`, `TrainerLogicHost.Gate`).
- **Entrenadores:** el motor adquiere el generador en su propio hilo STA. Si el hilo llamante ya lo retiene (`RngScope.HeldByCurrentThread`), la llamada se rechaza antes de esperar, porque si no se bloquearía para siempre.
- **Preparación:** la preparación de una operación (formularios del motor de entrenadores, captura de opciones y lectura de tablas) no sortea fuera de su ámbito.

### Riesgos pendientes de los editores secundarios

Encuentros estáticos (Gen6 y Gen7), intercambios Gen6, zonas de captura y el completado de encuentros salvajes eligen especies con `SpeciesRandomizer`. Este mezcla sus listas con `Util.Shuffle`, es decir, con el generador global, sin semilla propia ni retención exclusiva.

Si uno de ellos se ejecuta mientras otro hilo tiene un ámbito abierto, consume del generador de esa operación. Eso altera el resultado de los dos, aunque no corrompe datos. Se corregirá al integrarlos.

## Límites

- Perfiles, Batch y los editores secundarios no crean todavía semillas `dr-seed-1`.
- La misma semilla da el mismo resultado solo con las mismas entradas. Varias randomizaciones leen tablas cargadas en la sesión, y la equivalencia entre esas tablas y los archivos en disco no está demostrada: su capacidad sigue siendo `seeded`.
- **Entrenadores:** los campos estáticos de sus motores no se registran como estados aislados. Ninguno guarda estado aleatorio:
  - en Gen6: ases originales, perfil de historia, megaevoluciones, etiquetas, clases temáticas y filtro de potencia;
  - en Gen7: clases especiales, diccionario de megas y filtro de potencia.

  Todos se recalculan desde las opciones y las tablas en cada ejecución, bajo el cerrojo del motor. Una ejecución con otras opciones en medio no cambia el resultado siguiente.
- **`FirstMoveSequence`:** es el único estado estático aleatorio registrado. El saneado de movimientos de los entrenadores Gen7 lo usa, y se prueba por ese camino.
- No acredita reproducción exacta de ROMs: las suites son sintéticas y no usan ROMs ni validan el juego.
