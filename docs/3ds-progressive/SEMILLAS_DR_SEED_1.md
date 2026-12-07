# Semillas `dr-seed-1`

Motor de semillas del sistema de perfiles (P1.3-A). Define cómo se obtienen, reducen, aíslan y registran las semillas. No cambia ningún algoritmo de randomización ni integra todavía los editores: estos siguen creando sus semillas como hasta ahora.

Código: `pk3DS.Core/Randomizers/DrSeed.cs`, `pk3DS.Core/Randomizers/RngScope.cs` y `3DS.Progressive.App/Services/HistoryRng.cs`. Pruebas: `--seed-only` ([RUNNER_PRUEBAS.md](RUNNER_PRUEBAS.md)).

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

## Límites

- Sin integración en editores, perfiles ni Batch (P1.3-B y siguientes). Los resultados actuales no cambian.
- No acredita reproducción exacta de ROMs: la suite es sintética y no usa ROMs ni valida el juego.
