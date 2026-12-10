# Historial: extensión V3

Registra, junto al historial del proyecto, los datos que una operación necesita para describirse y reproducirse. Los algoritmos de randomización no cambian y el diario se escribe como antes.

## Archivos

| Archivo | Papel |
| --- | --- |
| `3ds-progressive-history.json` (o `history/<id>.json`) | Diario canónico: existencia, orden, archivos y deshacer. Su formato no cambia. |
| `….v3.json` | Extensión subordinada: solo añade datos a entradas del diario. Se crea con la primera operación descrita. |
| `.progressive-blobs/<SHA-256>` | Contenidos incorporados, verificados por su huella. |

La entrada del diario se escribe en su forma normalizada de siempre (sin `Seed` en las randomizaciones). La semilla usada queda solo en la extensión.

## Operaciones registradas

| Editor | Tipo | Semilla y generador | Capacidad potencial |
| --- | --- | --- | --- |
| Batch de movimientos | `moves.randomize` / `moves.metronome` | propia (`local-random`) / ninguna | exacta |
| Batch de Pokémon | `personal.randomize` | `global-util-rand` | sembrada |
| Batch de Pokémon | `personal.modify` (template de estadísticas incorporado) / `personal.ban-traps` | ninguna | exacta |
| Evoluciones | `evolutions.randomize`, `.every-level` / `.customize` / `.remove-trade` | global / propia con tablas de sesión / ninguna | sembrada / sembrada / exacta |
| Movimientos huevo | `egg-moves.randomize` | `global-util-rand` | sembrada |
| Level Up | `level-up-moves.randomize` / `.metronome` | `global-util-rand` / ninguna | sembrada / exacta |
| Entrenadores | `trainers.randomize` (template efectivo incorporado: reglas, límites, escalado, potencia de movimientos, objetos y exclusiones) | `global-util-rand` | sembrada |

### Editores secundarios

| Editor (juegos) | Tipos | Qué se registra |
| --- | --- | --- |
| MT/MO (X/Y, ORAS, SM, USUM) | `machines.randomize`, `machines.presets`, `machines.compatibility` | opciones, exclusiones, semillas, filas cambiadas a mano; la compatibilidad, sus dos ajustes |
| Tutores (ORAS, USUM) | `tutors.randomize`, `tutors.presets`, `tutors.compatibility` | alcance, exclusiones, precios, semillas |
| Tiendas (X/Y, ORAS) | `shops.randomize`, `shops.presets` | opciones, alcance, catálogo y prohibidos, precios fijos, borrador manual, mentas |
| Tiendas (SM, USUM) | `shops.randomize`, `shops.presets` | cada preset en orden con su semilla y restricciones, compra única y lista blanca, tiendas tocadas a mano |
| Intercambios | `trades.randomize`, `trades.accept-any` | opciones |
| Estáticos (X/Y, ORAS, SM, USUM) | `statics.randomize`, `statics.totem-bst`, `statics.totem-level-caps`, `statics.gift-baseline` | opciones (en Gen6, las efectivas de cada perfil), reglas Totem |
| Salvajes | `encounters.randomize` | opciones y rangos BST; en SM/USUM, el template Wild efectivo incorporado |
| Objetos de campo | `field-items.randomize` | opciones, alcance elegible, mentas y template efectivo (en SM/USUM el diario solo guarda identificador, alcance y semilla) |
| Pickup | `pickup.randomize` | tabla de probabilidades, mentas y objetos cambiados a mano |
| «Quitar formas Mega obtenibles» | `records.without-megas` | editor |

- Las aleatorias usan generador propio pero tablas cargadas en la sesión: capacidad `seeded`. Las compatibilidades MT/tutores, que solo usan bytes verificados, quedan como `exact` potencial.
- Los estáticos Totem reciben la semilla desde la vista; la lógica no cambia.
- Un perfil que los ejecuta (P1.4-C4) conserva en la configuración el modo CRO/CRR (`CroIntegrity`), los sorteos (`Draws`) y los pasos de tiendas tal como se registraron.
- En tiendas SM/USUM con varios presets aleatorios, la semilla principal es la del primero y cada paso guarda la suya.
- Volver a activar «aceptar cualquier Pokémon» cuando ya está activo no crea entrada.

- Se registra lo que se aplicó: la configuración queda congelada al preparar la propuesta. Una propuesta descartada, cancelada o fallida no deja entrada.
- Dependencias: huella previa de los archivos que se escriben y de los leídos que se conocen. Las tablas en memoria son las de la sesión.
- Level Up: el editor 3DS crea la semilla antes de generar la vista previa; antes la secuencia partía de un estado no registrado. El motor y sus sorteos son los mismos.
- Los replays de recetas, templates y Batch no se registran como operaciones: su historial queda como antes.
- Una randomización, un template o una compatibilidad válidos se pueden aplicar aunque no cambien nada, y se registran. Activar lo ya activo, cancelar o fallar no crea entrada.
- Capacidad exacta es potencial: ninguna operación queda verificada.

## Mapas (X/Y, ORAS, USUM)

| Edición | Tipo | Precondiciones (huella del registro antes de editar) |
| --- | --- | --- |
| Mover u orientar NPC y entrenadores | `map.npc-move`, `map.npc-view`, `map.trainer-facing` | zona (X/Y, ORAS) o paquete de eventos del área (USUM) |
| Enfermera y recordador | `map.nurse`, `map.move-reminder` | zona, lista de modelos del área y zona de la plantilla copiada; en USUM, eventos y personajes |
| Zonas de captura | `map.catch-zone` | bloques o regiones, zona, tablas y origen de la tabla copiada; celdas elegidas |
| Hierba visible (USUM) | `map.visible-grass` | bloque destino y bloque plantilla |
| Restauraciones (USUM) | `map.restore` | registros actuales; nombra la instancia que restaura |

Cada registro guarda la instrucción, sus parámetros e identificadores. No incorpora contenido del juego; los respaldos para deshacer siguen siendo locales. Restaurar no es volver a ejecutar: su cobertura y su reproducción son `none`, lo contenido nunca resulta completo y una receta creada desde el historial la informa como omitida. Al crear un perfil desde el historial, una edición y su restauración solo se omiten juntas si el diario acredita que el archivo volvió a sus bytes anteriores y nada más los usó; si no, la restauración se omite y la edición restaurada lo declara. Profile V2 ejecuta todas las ediciones de mapas salvo `map.restore` (P1.4-D3, ver PROFILE_V2.md, «Mapas»).

## Ediciones manuales

Las ediciones de Pokémon, movimientos, evoluciones, Level Up, entrenadores, encuentros, estáticos, objetos, tabla de tipos, MT, tutores, Pickup y tiendas se registran como `record.edit`, solo con los valores que el usuario cambió.

| Clasificación | Significado | Exige precondiciones |
| --- | --- | --- |
| `absolute` | el valor significa lo mismo sea cual sea el registro | no |
| `relative` | depende de la estructura del registro (ranuras, filas, bits) | sí |
| `after-random` | el archivo lo había escrito una randomización que sigue vigente | sí |

- En Level Up se registran las filas quitadas, las añadidas con su lugar dentro de su nivel y el cambio de orden de las que siguen (posiciones, no movimientos).
- Las precondiciones son huellas de los miembros afectados (los movimientos empaquetados, uno a uno) o de los bytes que cambian en un archivo plano; nunca de la ROM completa.
- La detección de `after-random` es por archivo, salvo donde se demuestra por registro: una randomización de movimientos, evoluciones o movimientos huevo con un alcance explícito que no incluye el registro editado no lo escribe, y la edición no queda detrás de ella. En el resto puede ser más estricta de lo necesario. Un resultado aleatorio no se convierte en valor fijo.
- Lo que una edición necesita lo decide su contrato, no su clasificación: las de valores (Pokémon, movimientos, campos simples, tabla de tipos, MT y tutores Gen7) llevan sus huellas como evidencia de reproducción; las estructurales (ranuras, filas, bits, Pickup y tiendas a mano) como precondiciones obligatorias. Al crear un perfil, las primeras pasan a `inputs` ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Ediciones manuales»). Solo una variante reconocida y completa, con campos acreditables sin el proyecto (`PersonalValues`, `MoveValues`, celdas y filas de MT y tutores), es de valores; las ediciones `record` (sus campos dependen del proyecto) y lo desconocido o incompleto conservan sus condiciones.
- `Mandatory` (opcional, solo en `record.edit` aplicados desde un perfil): las precondiciones `file` y `record` que declaró el perfil. Es un subconjunto de `Preconditions` y siempre vuelve a ser condición al reconstruir; sin él (capturas del editor, registros anteriores) no se presume ninguna procedencia.
- Las MT Gen7 registran también `SynchronizeDescriptions`; una captura anterior sin él se lee como verdadero, que es lo que hacía el único editor que la registraba.
- Tiendas SM/USUM: `Steps` conserva en orden los presets (cada uno con su semilla) y las ediciones manuales intercaladas (`manual`), ranura a ranura; cambiar un precio no fija el objeto.
- Tiendas X/Y y ORAS: el borrador manual precede a las reglas (`ManualBeforeRules`).
- Filas reordenadas o desplazadas, o un preset interrumpido: cobertura `partial` con `Diagnostic`; no se inventa el orden.
- MT, tutores y Pickup distinguen los cambios manuales posteriores a su randomización y su valor anterior.
- Textos, recursos, mecánicas nativas y templates tienen sus propios tipos (abajo). Los replays de recetas no se registran.

## Mecánicas nativas

Player Level Caps, mentas e iconos, Persistent Items, Caramelo multiuso, Mega Ability Sync, Disfraz, Multitipo, Sistema Alfa, O-Poderes, Shiny Rate, ajustes Gen7, integridad CRO, activación de zonas de captura, recordador USUM, Mega desde el inicio y clases de entrenadores X/Y se registran como instrucción (`patch.*`): estado (`enabled`, `disabled`, `removed`, `applied`), requisitos de juego y capacidad, parámetros y ajustes efectivos y huellas previas de los bytes o registros que cambian. Nunca se copia el binario. Las recetas CRO externas contienen bytes del juego: se registran sin cobertura.

## Templates

- CSV de movimientos y evoluciones (`template.csv`): contenido incorporado por SHA-256, ajustes, alcance y reglas, con el formato portátil del Global Template. Cada aplicación se registra, también repetida o sin cambios. El template de estadísticas viaja dentro de `personal.modify`; `template.stats` no tiene formato propio ni ejecutor. Profile V2 ejecuta `template.csv` y `template.authored` (P1.4-D2, ver PROFILE_V2.md, «Templates»).
- Templates del estudio (`template.authored`): un bloque con una parte por guardado (identidad y dependencias propias) y un registro de cierre. Solo está completo mientras sigan vigentes el cierre y todas sus partes; un fallo, una interrupción o deshacer un guardado lo dejan incompleto.
- El balance de movimientos incluido con la aplicación incorpora exactamente el contenido usado (su CSV o sus reglas integradas) y se distingue de un CSV propio.

## Aplicaciones de Global Template

- Cada aplicación es un bloque heredado (`global-template.apply`) en su entrada principal; las filas por acción no son operaciones aparte. Cargar o editar no registra nada.
- Guarda el nombre y la huella de la receta, sus acciones en orden, la semilla, la semántica `legacy-shared-stream` y una copia de la receta incorporada por SHA-256.
- La copia se filtra como un perfil compartible: sin textos, recursos ni rutas locales. Lo que queda fuera se enumera y la cobertura pasa a `partial`. Capacidad potencial máxima `seeded`.
- Deshacer y rehacer actúan sobre el bloque y conservan su identidad. Varias aplicaciones consecutivas se conservan todas.

## Textos, GARC y recursos

Textos, diálogos de intercambios, GARC Shuffler, imágenes, vídeos, SMDH, recursos y restauraciones de archivos se registran como locales (`text.*`, `garc.shuffle`, `resource.replace`, `local.restore`): sin cobertura ni reproducción, con el motivo, sin textos ni contenido.

## Avisos e inventario

- Si un cambio se guarda sin quedar descrito por completo (extensión que no puede escribirse, operación sin describir, parcial o local) se muestra una línea en la barra de estado, una vez por causa. El historial muestra el diagnóstico y la exportación lo incluye.
- El inventario de puntos de escritura y de identificadores de acción está en el código y se comprueba automáticamente.
- Matriz por familia y módulo: [HISTORIAL_V3_MATRIZ.md](HISTORIAL_V3_MATRIZ.md).

## Contrato

- Cada registro enlaza por identificador de entrada y por `EntrySha256`, calculado con la codificación `drc-entry-1` (orden de campos y longitudes explícitos; no depende de la sangría ni del orden de propiedades). `Section` queda fuera porque las versiones que no la conocen la descartan.
- Operación: `OperationId` (definición), `ApplicationId` (ejecución), `InstanceId` (siempre nuevo), tipo y versión de algoritmo del registro central, configuración con huella `drc-json-1`, semilla, dependencias, precondiciones, contenidos incorporados, cobertura y reproducción.
- Semillas: `legacy-int32` conserva cualquier `Int32`, también negativos. `dr-seed-1` usa una semilla maestra de 64 bits como texto decimal y valores de 32 bits no negativos; registra además su derivación completa (ROM, clave de operación, semilla efectiva y flujos), que se recalcula al validar ([SEMILLAS_DR_SEED_1.md](SEMILLAS_DR_SEED_1.md)). Identidades distintas no garantizan semillas distintas.
- Dependencias: huellas de los archivos que la operación leyó, tomadas antes del sorteo. Las tablas de sesión solo se acreditan si coinciden con su archivo. Si alguna dependencia no escrita cambió entre la vista previa y la aplicación, el guardado se rechaza sin escribir ([SEMILLAS_DR_SEED_1.md](SEMILLAS_DR_SEED_1.md#equivalencia-de-entradas-p13-d)).
- Condiciones (P1.4-C3, opcionales): `Requires` (requisitos `game:`, `patch:` o `capability:` que el tipo no implica) y `DependsOn` (`OperationId` de la misma aplicación sin las que la operación no se aplica). Solo las escribe la aplicación de un perfil y se omiten si no hay ninguna; `[]` se rechaza. Los historiales anteriores no cambian y no se les inventa ninguna. Una versión anterior de la aplicación rechaza el registro que las lleve (campo desconocido), lo conserva y trata la entrada como sin describir.
- Cobertura y reproducción son independientes. `Potential` indica lo que los datos permitirían; `Verified` solo existe si se comprobó comparando salidas. Las entradas sin extensión no pasan de «reglas».
- Lectura estricta: campos desconocidos, propiedades repetidas, tipos o algoritmos desconocidos, identificadores repetidos o huellas distintas dejan el registro sin efecto, con diagnóstico.

## Persistencia

- Diario, extensión y archivos del juego se confirman en la misma transacción. La recuperación admite, fuera del proyecto, solo la ruta exacta del diario y la de su extensión.
- Leer o abrir un proyecto no crea, repara ni migra la extensión. Una edición sin operación descrita no la toca.
- Los registros rechazados nunca se borran. Una extensión ilegible se aparta intacta como `.corrupt-<fecha>` en la siguiente escritura; una de formato desconocido se deja sin tocar y la operación queda sin extensión.
- Una versión anterior puede reescribir el diario: los registros siguen válidos y sus entradas nuevas quedan sin extensión.
- Con carpeta de estado externa (`PROGRESSIVE_STATE_DIR`), un guardado con extensión interrumpido solo lo recupera una versión que la conozca; una anterior lo rechaza sin modificar nada.

## Operaciones sin cambios, canceladas y fallidas

- Una operación descrita que termina bien y no cambia ningún archivo se registra, con la marca `NoFileChanges`: con otra semilla las mismas reglas pueden cambiar algo. Las ediciones sin operación descrita siguen sin crear entrada.
- Cancelar no llega a guardar; un fallo revierte la transacción. Ninguno deja entrada.
- Esa entrada se deshace y rehace desde el historial (punto de restauración vacío, contado aparte). «Deshacer último cambio» sigue buscando cambios de archivos.

## Deshacer, rehacer, exportar

- Deshacer una entrada con extensión registra la reversión de su instancia (`revert`); deshacer el deshacer la restaura (`restore`). Se restauran archivos: no se vuelve a randomizar.
- La exportación sin extensión no cambia. Con extensión añade `Version: 3`, `Extensions` y `Blobs`; las versiones anteriores siguen leyendo sus entradas. La importación valida ambos sin escribir en ningún proyecto.

## Pruebas

`--history-v3-only` y `--history-capture-only` (sintéticas, en CI). No hay comprobación en juego.
