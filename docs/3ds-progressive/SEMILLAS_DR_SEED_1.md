# Semillas `dr-seed-1`

Motor de semillas del sistema de perfiles. Define cómo se obtienen, reducen, aíslan y registran las semillas, y cómo lo usan las randomizaciones principales y secundarias de los editores 3DS (ver «Integración en los editores 3DS» y «Editores secundarios»). No cambia ningún algoritmo de randomización.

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

Profile V2 (P1.4-B) añade dos esquemas para las recetas convertidas, solo como esquema del perfil: `xy-v1` (la serie fija de X/Y de Batch) y `legacy-int32` por ejecución. Describen el flujo compartido de la receta, que sus operaciones consumen sin semilla propia (`rng.mode: "shared"`), y no se mezclan con `dr-seed-1` como esquema del documento ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Flujo heredado y semillas»). Un perfil `dr-seed-1` creado desde el historial (P1.4-C1) lleva en cambio cada aplicación de Global Template como flujo heredado incrustado, con su semilla `legacy-int32` registrada, y cada operación con su semilla registrada como `explicit` ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Flujos heredados incrustados»).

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

Alcance: Pokémon (Personal), movimientos, evoluciones (motor original y ajustes personalizados), movimientos huevo, Level Up, entrenadores y encuentros salvajes de X/Y, ORAS, Sol/Luna y Ultra Sol/Ultra Luna. Los editores secundarios siguen el mismo contrato (ver «Editores secundarios»).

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

### Concurrencia

`Util.Rand` es único en el proceso, así que una ruta que vuelva a sembrarlo mientras otro hilo trabaja en su ámbito cambiaría el generador de ese ámbito.

- **Rutas heredadas:** en Pokémon, evoluciones, movimientos huevo, Level Up (también en su receta) y entrenadores retienen el generador con `RngScope.Exclusive` mientras siembran y sortean. Así esperan a los ámbitos abiertos en lugar de reemplazar su generador, y conservan su semilla y su secuencia.
- **Rutas con generador local:** las heredadas de movimientos, encuentros salvajes y todos los editores secundarios no comparten estado y no lo necesitan.
- **Orden de adquisición:** primero el generador (ámbito o `Exclusive`) y después los cerrojos propios del servicio (`RandomGate`, `TrainerLogicHost.Gate`).
- **Entrenadores:** el motor adquiere el generador en su propio hilo STA. Si el hilo llamante ya lo retiene (`RngScope.HeldByCurrentThread`), la llamada se rechaza antes de esperar, porque si no se bloquearía para siempre.
- **Varios equipos por jefe:** el equipo *n* (desde 2) de un entrenador usa los cuatro primeros bytes (little-endian, sin el bit de signo) del SHA-256 de `trainer-team/{semilla}/{n}`. El primero no consume nada distinto: es el mismo con y sin la opción.
- **Preparación:** la preparación de una operación (formularios del motor de entrenadores, captura de opciones y lectura de tablas) no sortea fuera de su ámbito.

## Editores secundarios

Integrados en P1.3-C con el contrato de «Integración en los editores 3DS»: la acción directa del editor crea la operación (`OperationSeeds`) antes de sortear, el servicio la consume y Historial V3 registra la semilla usada. Todos sortean con un generador local `new Random(Seed32)`. La ruta `dr-seed-1` lo hace dentro de `RngContext.Scope()`, porque su registro exige aislamiento `scoped`.

| Editor | XY | ORAS | SM | USUM | Dónde se crea la operación | Tipo registrado |
|---|---|---|---|---|---|---|
| Estáticos y regalos | sí | sí | sí | sí | `Preview` del editor | `statics.randomize` |
| Reglas Tótem por BST | — | — | — | sí | `PreviewTotemRules` (vista Tótem) | `statics.totem-bst` |
| Intercambios (ofertas) | sí | sí | — | — | `Preview` del editor | `trades.randomize` |
| MT/MO | sí | sí | — | — | `Preview` del editor | `machines.randomize` |
| MT Gen7 | — | — | sí | sí | «Randomizar MT» (`RandomizeMachines`) | `machines.randomize` |
| Tutores | — | sí | — | sí | `Preview` (ORAS); «Randomizar tutores» (USUM) | `tutors.randomize` |
| Tiendas | sí | sí | sí | sí | `Preview` y vista Gen6; vista Gen7 | `shops.randomize` |
| Pickup | sí | sí | sí | sí | «Randomizar» (`Randomize`) | `pickup.randomize` |
| Objetos de campo | sí | sí | sí | sí | `Preview` del editor | `field-items.randomize` |
| Hierba de una zona de captura | sí | — | — | — | `Preview` de la zona, solo si hay que generar hierba | `map.catch-zone` |

- **Sin sorteo, sin semilla.** Las acciones cuyas opciones no sortean no crean operación ni registran semilla: habilitar intercambios, presets de MT/MO y de tutores, Caramelos Raros y presets de tiendas, topes de nivel Tótem, regalos por BST y zonas de captura sobre hierba válida.
- **Borradores con varios sorteos (MT y tutores Gen7).** Cada sorteo es una operación nueva.
  - **Registro.** La operación guardada conserva en `Draws` (dentro de su configuración V3) el registro RNG completo de cada sorteo, en orden. Es el mismo registro que guarda Historial V3: esquema, maestra, derivación y flujos.
  - **Sorteos heredados.** Un sorteo `legacy-int32` figura tal cual, sin derivación inventada.
  - **Clave.** La operación se registra con la clave del último sorteo, como exige el contrato V3, que admite un único registro RNG por operación.
  - **Compatibilidad.** `Seeds` conserva las semillas de 32 bits para los lectores anteriores.
  - **Ediciones manuales.** Las ediciones de MT hechas antes de un sorteo (`ManualBefore`) indican con `BeforeDraw` su posición en `Draws`. Así son inequívocas aunque dos semillas de 32 bits coincidan; `BeforeSeed` se mantiene. Las posteriores al último sorteo están en `ManualAfter`.
  - **Tutores.** Un sorteo de tutores reemplaza todas las filas, así que solo influyen el último sorteo y `ManualAfter`.
  - **Reproducción y límite.** Con `Draws` y las ediciones se reproducen los bytes finales (`--seed-integration-only`). El verificador V3 solo comprueba la derivación del registro principal. Las entradas de `Draws` se validan al reproducirlas (`RngContext.Reproduce`), y su verificación integral en el historial queda fuera del contrato actual.
- **Tiendas Gen7.** La vista mantiene la operación al reconstruir la vista previa (`OperationSeeds.Again`: mismas semillas, flujos registrados de nuevo). «Generar vista previa» y cada guardado empiezan una operación nueva.
- **Pickup.** La operación se crea al pulsar «Randomizar» y queda en el borrador hasta aplicarlo o descartarlo.

### Flujos internos

Solo la receta de tiendas Gen7 tiene pasos aleatorios diferenciados, que antes compartían la misma semilla con generadores separados. Cada paso sortea ahora de su flujo, `Derive(s_op, "stream", nombre)`:

| Flujo | Paso |
|---|---|
| `shops.regular` | Randomizar tiendas regulares |
| `shops.bp` | Randomizar tiendas de PB |
| `shops.ban-ability-capsule` | Sustituir la Cápsula Habilidad |

- Los nombres son identidades estables. Se registran solo los flujos de los pasos que se ejecutan, en orden de uso, y cada paso guarda en `Steps` la semilla de 32 bits que usó.
- **Paso sin sorteos frente a paso sin cambios.** Un paso aleatorio que se ejecuta recibe siempre su flujo y su semilla, aunque al final no sortee nada; un paso desactivado no recibe ninguno de los dos.
  - La sustitución de la Cápsula Habilidad registra además en `Steps` el número de valores sorteados (`Draws`, uno por cada cápsula sustituida). Con `Draws: 0` no había cápsulas y no sorteó nada.
  - Las randomizaciones regulares y de PB siempre sortean, aunque el resultado no cambie nada.
  - Las recetas heredadas no cambian de resultado: `Draws` es solo un dato del registro.
- Activar o desactivar un paso no cambia las semillas de los demás. Esto no implica independencia de datos: la sustitución de la Cápsula actúa sobre el resultado de los pasos anteriores.
- El resto de editores sortea una única secuencia (por ejemplo, objetos de campo sustituye y luego mezcla con el mismo generador), así que no se divide.
- Las recetas, plantillas, Batch y las semillas `int` explícitas mantienen la semilla compartida heredada para todos los pasos.

### Rutas heredadas de los editores secundarios

- Los puntos de entrada con semilla `int` (`Preview(…, int)`, `PrepareDraft(…, int)`, `RandomizeMachines(int)`, `RandomizeTutorMoves(int)`, `Randomize(…, int)`, `PreviewTotemRules(…, int)`, `NativeGen7MartBridge.Prepare(…, int)` y la semilla de hierba de una zona de captura) conservan `legacy-int32`, negativas incluidas, sin ámbito.
- Las reproducciones con captura suprimida siguen creando su semilla `legacy-int32` (`OperationSeeds.ForLocalEditor`).

### Generador global

Revisado en P1.3-C: los estáticos (Gen6 y Gen7), los intercambios Gen6, la hierba de las zonas de captura y el completado de encuentros salvajes solo llaman a `SpeciesRandomizer.GetAllowedSpeciesPool()`, que filtra sin sortear. No llaman a `Initialize`, `GetRandomSpecies` ni `Util.Shuffle`, y sus sorteos usan su generador local. Sus rutas heredadas no consumen `Util.Rand` y no necesitan `RngScope.Exclusive`. Lo comprueba `--seed-integration-only` sustituyendo `Util.Rand` por un generador que falla al usarse.

## Equivalencia de entradas (P1.3-D)

La sesión mantiene en memoria Personal, movimientos, Level Up y evoluciones (`GameConfig.SessionTables`). Antes de sortear, `SessionInputs` compara registro a registro cada tabla que la operación lee con lo que carga su archivo. Usa el mismo analizador y no modifica la memoria al leerla (`PersonalInfo.Snapshot`, `GameConfig.TableRecords`).

- **Operación nueva** (`dr-seed-1`, reproducción explícita o acción directa que no sortea): recarga solo las tablas distintas (`GameConfig.LoadTable`), a partir de los mismos bytes cuya huella acredita. Una sesión abierta y una nueva leen las mismas entradas y dan los mismos bytes.
- **`legacy-int32` y reproducciones con captura suprimida:** leen la sesión como siempre. Una tabla distinta de su archivo no se acredita, y el registro pasa de `seeded` o `exact` a `rules` con el motivo. El resultado heredado no cambia.
- **Entrenadores:** antes recargaban siempre las cuatro tablas. Ahora recargan solo las distintas, con el mismo resultado en todas las rutas.
- **Level Up con orden por potencia:** la ruta heredada sigue recargando el archivo de movimientos completo, como antes.
- **Tabla ausente o ilegible:** una operación nueva se detiene antes de sortear, sin escribir nada. Una heredada no la acredita.
- **Aplicación:** `ProjectHistory.Commit` recalcula las huellas de las dependencias que no reemplaza, incluidos los destinos que quedan sin cambios. Si alguna cambió o falta, lanza `StaleProposalException` antes de escribir nada. La transacción verifica los archivos que reemplaza. Las aplicaciones en bloque (templates compuestos) quedan fuera, para P1.4.
- **Una huella por archivo:** si los sorteos de un mismo borrador (MT y tutores Gen7) leyeron versiones distintas de un archivo, la propuesta se rechaza; no se elige ninguna. Esos sorteos solo consumen el número de movimientos, pero el registro guarda una sola huella por archivo y no puede representar dos lecturas.
- **Concurrencia:** el cerrojo de `GameConfig` protege la comprobación y la recarga; es un cerrojo hoja que no toma el generador ni el cerrojo del motor de entrenadores, así que no altera el orden aprobado en P1.3-B. Recargar sustituye la tabla sin modificar los objetos que un motor ya tiene. La propuesta conserva un resumen de los registros que verificó y la versión de cada tabla (`GameConfig.TableVersion`), que aumenta cada vez que la tabla se recarga con un contenido distinto del que tenía. Al aplicarla se rechaza si cambió cualquiera de los dos, aunque el archivo coincida.
  - **A → B → A:** los sorteos pueden ejecutarse en segundo plano (`Task.Run`) mientras otra vista guarda y deshace. Una recarga a B y otra de vuelta a A durante el sorteo deja el mismo resumen, pero la versión aumenta dos veces, así que se rechaza.
  - **Tabla ausente:** una tabla ausente al preparar y presente al aplicar, o al revés, no se considera intacta.
  - **Sin efecto:** recargar el mismo contenido (los editores recargan tras guardar) no cambia ni el resumen ni la versión, y no rechaza nada.
  - **Alcance:** la garantía cubre los cambios por recarga, que es como la aplicación modifica las tablas de sesión; ningún código de la aplicación edita sus registros en sitio. No cubre un registro editado en memoria y restaurado durante el mismo sorteo.
- **Registro:** el motivo de una operación verificada es «Las tablas de la sesión que usa coincidían con los archivos acreditados.». La capacidad sigue en `seeded`. La comparación de salidas de [P1.3-E](#acreditación-binaria-p13-e) acredita escenarios concretos, no cada registro, y no cambia el esquema.

### Dependencias por editor

| Editor | Tablas de sesión verificadas | Leídas del disco por el editor |
|---|---|---|
| Pokémon (Personal) | — | `personal` (destino), template de estadísticas, `code`. El motor no lee tablas de sesión: `TMInheritance` y `ModifyLearnsetSmartly` están desactivados. |
| Movimientos | — | `move` (destino) |
| Evoluciones (motor original y personalizadas) | `personal` | `evolution` (destino) |
| Movimientos huevo | `personal`, `move` | `eggmove` (destino) |
| Level Up | `personal`, `move` | `levelup` (destino). El Metrónomo no lee tablas y no acredita ninguna. |
| Entrenadores | `personal`, `move`, `levelup`, `evolution` | `eggmove`, `encounterstatic`, `code`, `trdata`, `trpoke` |
| Encuentros salvajes | `personal` | `encdata` (destino); Gen7: `zonedata`, `worlddata` |
| Estáticos Gen7 | `personal`, `move`, `levelup` | `code` |
| Tótem USUM | `personal`, `levelup` | Los topes no sortean y se verifican como acción directa. |
| Estáticos Gen6, intercambios Gen6 | `personal` | Su archivo, fijado al abrir el editor. |
| Hierba de zona de captura (X/Y) | `personal` | Solo cuando sortea. |
| MT/MO y tutores Gen7 | `move` (solo el número de movimientos) | `code`, tienda de tutores. Cada sorteo verifica y acredita lo que leyó. |
| Tiendas Gen7 | — | `item` solo cuando la vista previa parchea precios o vitaminas, con la huella de los bytes que parchea; dependencias de mentas. Los pasos de inventario leen solo nombres de objetos. |
| MT/MO y tutores Gen6, compatibilidades, tiendas Gen6, Pickup, objetos de campo | — | Sus archivos, fijados al abrir el editor y verificados al aplicar. Los tutores ORAS fijan el número de movimientos al abrir el editor y no lo acreditan: ningún editor cambia ese número. |

## Acreditación binaria (P1.3-E)

`--seed-matrix-real` ([RUNNER_PRUEBAS.md](RUNNER_PRUEBAS.md)) compara salidas reales. Usa copias privadas de extracciones de las cuatro familias, cuya identidad e integridad se verificaron antes de empezar:

- Title ID y código de producto de la cabecera NCCH.
- Cadena de hashes: ExHeader, ExeFS y árbol IVFC completo de la RomFS.
- Contenido extraído comparado archivo por archivo con la RomFS verificada.

Las tres ejecuciones parten de copias idénticas:

- **A:** contextos `dr-seed-1` nuevos con una maestra fija, en una sola sesión.
- **B:** reproducción explícita (`RngContext.Reproduce`) de los contextos que A registró. En los borradores, cada sorteo de `Draws` por orden. El proyecto se reabre antes de cada paso.
- **C:** otra maestra.

Resultados:

| Título (NCCH) | Pasos | Archivos | Modificados | A = B (por paso y manifiesto) | C varía | Comprobaciones |
|---|---|---|---|---|---|---|
| Y (0004000000055E00) | 16 | 664 | 15 | sí, 16/16 | 16/16 | 89 |
| Rubí Omega (000400000011C400) | 16 | 666 | 14 | sí, 16/16 | 16/16 | 89 |
| Luna (0004000000175E00) | 14 | 677 | 23 | sí, 14/14 | 14/14 | 81 |
| Ultra Luna (00040000001B5100) | 16 | 759 | 23 | sí, 16/16 | 16/16 | 89 |

- **Sin cambios de archivos:** ningún título añade ni elimina archivos del juego. La fuente sigue intacta al terminar.
- **Igualdad de A y B:** los manifiestos ordenados SHA-256 de A y B son iguales en los cuatro títulos (RomFS, ExeFS y cabeceras). Siguen iguales después de deshacer dos sorteos, rehacer uno con el deshacer de su deshacer y volver a ejecutarlos desde el registro.
- **Sorteos múltiples:** en los borradores de MT (Luna y Ultra Luna) y de tutores (Ultra Luna), B reproduce los dos sorteos de `Draws`, con la edición manual intermedia.
- **Flujos de tiendas Gen7:** B reproduce los tres flujos de las tiendas Gen7.
- **Dependencias:** la secuencia encadena Personal, movimientos, Level Up y entrenadores, así que B reproduce también esas dependencias.
- **Rutas heredadas:** la ruta `legacy-int32` se reproduce con su semilla registrada.
- **Hierba de X/Y:** la reparación aleatoria de hierba en Y sortea su hierba de forma reproducible. El bloque de suelo pintado no depende de la semilla.
- **Integridad CRO/CRR:** correcta al empezar y al terminar.
  - El último paso es la herramienta existente «Reconstruir hashes CRO y CRR», determinista, sin semilla y registrada.
  - La herramienta corrige un comportamiento anterior a P1.3 que la matriz puso de manifiesto: los estáticos Gen6 escriben `DllField.cro` y `DllPoke3Select.cro` sin sus hashes, las tiendas Gen7 no actualizan `static.crr` y los tutores USUM dejan `Shop.cro` sin hashes.
  - No se corrige en P1.3.
- **Variación en C:** `--seed-matrix-report` compara las entradas de cada paso de C con las de A: archivos sustituidos, dependencias y precondiciones del historial.
  - **Solo semilla:** entradas idénticas y resultado distinto. Lo cumplen Personal y movimientos en los cuatro títulos, los objetos de campo en Y y Pickup en Luna y Ultra Luna.
  - **Semilla y pasos anteriores:** en el resto de pasos con semilla, las entradas ya difieren porque las cambiaron los pasos previos. La variación no se atribuye solo a la semilla.
  - **Sin semilla:** la herramienta de hashes CRO/CRR solo varía porque varían sus entradas.
- **Deshacer, rehacer y nueva ejecución:** el historial de B registra seis entradas tras la secuencia en cada título:
  1. deshacer el último sorteo con punto de restauración;
  2. rehacer (`restore`, deshaciendo el deshacer);
  3. deshacerlo de nuevo;
  4. deshacer el sorteo anterior;
  5. y 6. las dos nuevas ejecuciones, en el orden original, con su contexto explícito: `dr-seed-1` `explicit` con la operación de A, o `legacy-int32` con la semilla de A.

  | Título | Pasos deshechos y vueltos a ejecutar |
  |---|---|
  | Y | hierba de la zona de captura y encuentros `legacy-int32` |
  | Rubí Omega | objetos de campo y encuentros `legacy-int32` |
  | Luna | tiendas y Pickup |
  | Ultra Luna | Pickup y Tótem BST |
- **Reconstrucción:** se hizo una vez para Y y otra para Ultra Luna, a partir de la copia A.
  - La reextracción coincide archivo por archivo con la copia: 656 y 750 archivos de RomFS y ExeFS.
  - `--seed-matrix-verify` lo comprueba sobre las reextracciones existentes, sin reconstruir.
  - **ExHeader completo:** 2048 bytes en ambas. Y no tiene ninguna diferencia. Ultra Luna solo difiere en 0x0D (`00` → `01`): el bit 0 de las opciones SCI, «`code.bin` comprimido». La reconstrucción guarda `code.bin` comprimido y la reextracción lo descomprime.
  - **Cabecera NCCH, campo a campo:**
    - Sin cambios: magia, ID de partición, ID de programa, código de producto, versión NCCH, tamaño del ExHeader e indicadores 0x188–0x18E.
    - Propios de la reconstrucción: firma, tamaño del contenido, regiones, hashes de los superbloques, hash del ExHeader (coincide con el ExHeader reextraído) y cifrado de clave fija (0x18F).
    - Código de creador: siempre `01`, el valor que CTRUtil escribe en toda reconstrucción (`CTR.cs`). Ultra Luna tenía `00`, Y ya tenía `01`, y la candidata aceptada de HOTFIX-03 también tiene `01`.
  - `plain` y logo: idénticos a los de la extracción.
  - **SHA-256 de las imágenes:**
    - Y: `8F27294FD7C00EF3D29B7D77EA54797AAF03A589C1BDEFC7C6BF5F860B3431A0`.
    - Ultra Luna: `0C6F8D14A8D49DD06B4E03F05577F11C7E5590FDC93C5DE2E833E76839D329F8`.


Alcance de la acreditación:

- **Qué se reproduce:** los contextos RNG registrados, aplicados mediante los servicios reales, paso a paso y con las mismas opciones que fija el probe. No es la ejecución íntegra desde un perfil: los perfiles y Batch no crean ni consumen contextos `dr-seed-1` (P1.4).
- **Verificada:** la reproducción de las secuencias de la tabla, en esos títulos, sobre una extracción inicial idéntica y en el mismo ejecutable: las mismas operaciones, en el mismo orden, con las opciones del probe.
- **Potencial, no verificada:** otros títulos de la misma familia (X, AS, Sol, Ultra Sol), otras opciones, otros órdenes, Batch, perfiles y otra versión de la aplicación.
- **Fuera:** la reproducción del contenedor `.3ds`. La reconstrucción no es determinista en los 0x2C bytes de `CardInfo.InitialData` del NCSD, así que se comparan componentes, nunca contenedores.
- **Validación jugable:** el propietario aprobó las dos candidatas, Y y Ultra Luna, con las 16 comprobaciones (8 por juego) y cerró P1.3. La aprobación cubre esas dos imágenes y sus secuencias. No se extiende a Rubí Omega ni a Luna, que solo tienen acreditación binaria, ni a otros títulos u opciones.

## Límites

- Perfiles y Batch no crean todavía semillas `dr-seed-1`.
- Fuera de este esquema: textos y GARC Shuffler (capturas locales que no viajan en perfiles), el editor de objetos (sin operación descrita) y las plantillas del estudio y Global Template (semilla propia heredada).
- La misma semilla da el mismo resultado solo con las mismas entradas. Desde P1.3-D las operaciones nuevas verifican sus tablas de sesión frente a los archivos acreditados; las rutas heredadas no, y lo indican. No hay verificación por comparación de salidas: la capacidad sigue siendo `seeded`.
- **Entrenadores:** los campos estáticos de sus motores no se registran como estados aislados. Ninguno guarda estado aleatorio:
  - en Gen6: ases originales, perfil de historia, megaevoluciones, etiquetas, clases temáticas y filtro de potencia;
  - en Gen7: clases especiales, diccionario de megas y filtro de potencia.

  Todos se recalculan desde las opciones y las tablas en cada ejecución, bajo el cerrojo del motor. Una ejecución con otras opciones en medio no cambia el resultado siguiente.
- **`FirstMoveSequence`:** es el único estado estático aleatorio registrado. El saneado de movimientos de los entrenadores Gen7 lo usa, y se prueba por ese camino.
- Las suites del CI son sintéticas. La reproducción con datos reales solo está acreditada en los escenarios de [P1.3-E](#acreditación-binaria-p13-e). La validación jugable se limita a las candidatas Y y Ultra Luna.
