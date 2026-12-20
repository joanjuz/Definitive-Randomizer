# Batch desde un perfil (juegos 3DS)

La sección **Batch ROM Builder** tiene dos pestañas:

- **Desde un perfil**: genera varias ROMs `.3ds` aplicando un perfil [Profile V2](../contracts/PROFILE_V2.md) de la biblioteca (o importado) a copias independientes del proyecto.
- **Receta clásica (Global Template)**: el Batch anterior, sin cambios ([HITO_16_GLOBAL_TEMPLATE_BATCH.md](HITO_16_GLOBAL_TEMPLATE_BATCH.md)).

No hay un motor nuevo. Cada ROM es una copia aislada del proyecto en la que `ProfileRunner` planifica y ejecuta el perfil igual que el [gestor de perfiles](GESTOR_PERFILES.md) lo hace sobre el proyecto, con `Rom = i`. Después, la copia se reconstruye con el servicio de reconstrucción existente (`GameRomRebuildService`). El servicio es `ProfileBatch`.

## Flujo

1. **Perfil**: un perfil oficial de la lista «Oficiales», con sus complementos (selección de solo lectura y semilla nueva por lote; ver [OFFICIAL_CATALOG.md](../contracts/OFFICIAL_CATALOG.md)), de la biblioteca, importado (Profile V2, Profile V1, Global Template o historial exportado, con los assets guardados junto a la receta incorporados por SHA-256; no se guarda en la biblioteca) o leído del informe de un lote anterior (**Repetir un lote…**). Un perfil de otro juego no se puede usar.
2. **Operaciones**: la selección respeta las dependencias declaradas y los flujos heredados, con la misma regla que el gestor (`ProfileEditing.Toggle`). El plan rechaza una selección que deja fuera una dependencia; una receta convertida de un único flujo se aplica entera.
3. **ROMs y semillas**: número de ROMs (1–50), semilla del lote, modo de semillas y, opcionalmente, qué ROMs generar.
4. **Salida**: carpeta fuera del proyecto, nombre base, Trimmed y conservar el proyecto extraído de cada ROM.
5. **Planificar lote**: valida todo sobre el proyecto, sin escribir nada. Ejecuta `ProfileRunner.Plan` para cada ROM y muestra la semilla de cada una y su archivo de destino. Solo hay una planificación a la vez. Cualquier cambio en la configuración invalida el plan; si la configuración cambia mientras se planifica, ese plan se descarta.
6. **Generar ROMs**: ejecuta el plan de la configuración actual. Se muestra el progreso global y el de cada ROM; **Cancelar** está disponible durante toda la ejecución. Mientras se genera, la pestaña del lote permanece al frente: no se puede pasar a la receta clásica, salir de la sección ni iniciar otra generación. Mientras la receta clásica genera ROMs, tampoco se inicia un lote por perfil.

## Semillas

- **Semilla del lote `S`** (`dr-seed-1`, entero de 64 bits sin signo): la fija del perfil, si la tiene (no admite otra), la indicada o una nueva registrada en el informe.
- **Semilla de ROM**: la ROM 1 usa `S`; la ROM `n` usa `Derive(S, "rom", n-1)` (`DrSeed.ForRom`). La ROM 1 de un lote equivale, por tanto, a aplicar el perfil con la semilla `S`.
- **Modo «Semillas del perfil»**: las operaciones con semilla derivada cambian en cada ROM; las semillas registradas y los flujos heredados incorporados se reproducen igual en todas. El plan lo advierte. Las semillas registradas nunca se modifican para dar variedad.
- **Modo «Nuevas semillas, mismas reglas»**: la regeneración aprobada del gestor (`ProfileEditing.Regenerate`) aplicada a la copia del perfil de cada ROM. Las semillas registradas pasan a derivarse de la semilla de la ROM y cada flujo incorporado recibe una semilla nueva, `ToSeed32(Derive(S_rom, "stream", "batch.regenerate.<k>"))`. Es determinista: la misma `S` da los mismos perfiles. El perfil guardado no cambia. No se aplica a una receta convertida de un único flujo. Las operaciones cuyo ejecutor necesita su semilla registrada (`RequiresRecordedSeed`: borradores de MT y tutores Gen7, tiendas Gen7 y plantillas del estudio) la conservan: repiten su resultado en todas las ROMs, y el aviso del plan deja de recomendar «Nuevas semillas» cuando todas las operaciones de semilla registrada lo necesitan.
- **Receta convertida** (`xy-v1` o `legacy-int32`): el flujo de cada ROM usa `ToSeed32(Derive(S_rom, "stream", "batch.legacy-draw"))` como sorteo de la ejecución (`ProfileV2Legacy.RunSeed`).

## Garantías

- El proyecto de origen solo se lee. Al empezar el lote se fijan sus **entradas comunes**: la huella de contenido (RomFS, ExeFS y las cabeceras de la instantánea) y, además, la huella de cada archivo que forma la copia y que la instantánea no incluye: las cabeceras del título (por ejemplo, `HeaderNCCH0.bin` y `HeaderNCCH.bin` de Rubí Omega y Zafiro Alfa) y el historial (diario, extensión V3, contenidos y originales de los editores de mapas). Como en el runner (P1.4), un guardado interrumpido se rechaza sin recuperarlo.
- Cada copia se compara, mientras se copia, con esas entradas: los mismos archivos con los mismos bytes. Si el contenido, una cabecera o el historial cambiaron, o apareció o desapareció alguno, la ROM se rechaza y el error nombra el primer archivo distinto. Así, todas las ROMs del lote parten de la misma identidad de título, contenido e historial inicial.
- Cada ROM usa su propia copia completa, sin enlaces: RomFS, ExeFS, ExHeader y cabeceras NCCH (como el Batch clásico), el historial del proyecto y los originales que guardan los editores de mapas. No se copian los puntos de restauración ni otros archivos del proyecto.
- Cuando el historial se guarda fuera del proyecto (`PROGRESSIVE_STATE_DIR`, desarrollo y pruebas), cada copia lo guarda en su propia carpeta `.batch-state`. En ese caso no se puede conservar el proyecto de cada ROM.
- En cada copia, el plan se repite y sus semillas deben coincidir con las planificadas.
- Nunca se reemplaza un archivo existente: el plan rechaza destinos, carpetas de proyecto, informes o copias de perfil que ya existan. El informe se crea solo si sigue sin existir al empezar; si apareció después de planificar, el lote no empieza.
- Una ROM se reconstruye con un nombre temporal y solo pasa a su nombre final después de comprobar su tamaño y calcular su SHA-256. Desde ese momento está publicada y figura como `completed` con su archivo y su SHA-256.
- Con «Conservar también el proyecto extraído», el proyecto se traslada después de publicar la ROM. Si el traslado falla, la ROM sigue siendo válida y el resultado lo distingue: `projectError` explica el fallo y la copia de trabajo se conserva (`retained`), sin eliminarse.
- Si una ROM falla, se registra el fallo y el lote continúa con la siguiente. Las ROMs completadas se conservan.
- **Cancelar** detiene el lote en el siguiente punto seguro. La ROM en curso no se genera y las siguientes quedan como canceladas. Una reconstrucción ya iniciada no se interrumpe: termina, se verifica y se conserva.
- La copia de trabajo de cada ROM se elimina al terminar. Se conserva si un motor externo no confirmó su cierre (P1.4) o si no se pudo trasladar el proyecto pedido. Ningún nivel de limpieza la elimina: la carpeta temporal del lote (`.definitive-temp-…` en la carpeta de salida) se conserva con ella y solo se borra el resto. El resultado muestra las rutas conservadas y el informe las nombra relativas a su carpeta (`retained`).
- El lote nunca acredita una reproducción exacta: `verified` es siempre `false`.

## Guía de niveles

Junto a cada ROM se guarda `<nombre>_<NN>_level-caps.txt`, leído de la copia de esa ROM tras aplicar el perfil ([GUIA_NIVELES.md](GUIA_NIVELES.md)). Nunca reemplaza un archivo existente; si no se puede escribir, el resultado de la ROM lo indica y la ROM sigue siendo válida. No figura en el informe del lote.

## Informe del lote

`<nombre>_profile-batch.json` (`definitive-randomizer-profile-batch`, versión 1), junto a `<nombre>_batch-profile.drprofile.json`, la copia exacta del perfil usado. El informe se reescribe tras cada ROM, por lo que un lote interrumpido conserva lo que produjo. Cada actualización comprueba antes que el archivo sigue siendo el último que escribió el lote: si se modificó, se reemplazó o se eliminó, no se sobrescribe y el lote se detiene (las ROMs siguientes quedan canceladas y el resultado lo explica).

Contiene:

- el perfil: identidad, nombre y huellas;
- la familia, la selección y las operaciones;
- las semillas: modo, semilla del lote, su origen y las fórmulas de derivación;
- el número de ROMs, las ROMs pedidas y el formato de salida;
- por ROM:
  - número y semillas: de ROM, sorteo del flujo y la semilla de cada operación con su tipo (`registered`, `derived`, `embedded-stream`, `legacy-stream` o `none`);
  - huella del perfil efectivo;
  - estado (`completed`, `failed`, `cancelled` o `not-requested`) y error;
  - archivo, SHA-256 y tamaño;
  - proyecto conservado (`project`) o el motivo por el que no se conservó (`projectError`), y la copia de trabajo conservada (`retained`);
  - huellas de contenido de entrada y salida;
  - aplicación, cobertura y reproducción potencial del runner.

No contiene rutas locales: los archivos se nombran relativos a la carpeta del informe y, en los mensajes de error, la carpeta temporal del sistema aparece como `%TEMP%`.

**Huella de contenido** (`content-manifest-v1`): SHA-256 de una línea `ruta=SHA-256` por archivo de RomFS, ExeFS y cabeceras, con rutas relativas con `/` en orden ordinal. Es la comparación válida entre dos ROMs: el SHA-256 del `.3ds` incluye metadatos NCSD que pueden variar entre reconstrucciones.

**Repetir un lote…** lee el informe y la copia del perfil, que debe tener la huella registrada. Carga el mismo perfil, la selección, el número de ROMs, la semilla y el modo con otro nombre base. Al terminar, compara la huella de contenido de cada ROM con la del lote original. Con **Solo estas ROMs** se vuelve a generar una ROM concreta.

## Pruebas

- `--profile-batch-only` (sintética, en el CI): plan sin escritura, semillas por ROM, varias ROMs, repetición, equivalencia con `ProfileRunner`, semillas registradas y regeneradas, receta convertida con el motor heredado, selección, fallos, cancelación, copias aisladas, copias conservadas, entradas comunes del lote, coherencia entre ROMs, proyectos e informe, planificación obsoleta, bloqueo entre pestañas, vista y capturas.
- `--profile-batch-real <extracción> <carpeta nueva>` (datos reales, no CI): dos ROMs Trimmed, repetición de una ROM sola desde el informe, equivalencia con el runner individual y origen sin cambios.

Ver [RUNNER_PRUEBAS.md](RUNNER_PRUEBAS.md).
