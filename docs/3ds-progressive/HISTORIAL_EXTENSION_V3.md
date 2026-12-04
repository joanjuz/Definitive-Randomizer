# Historial: extensión V3

Infraestructura para registrar, junto al historial del proyecto, los datos que una operación necesita para describirse y reproducirse. En esta entrega **ningún editor registra todavía operaciones** y los generadores aleatorios no cambian: un proyecto se comporta como antes.

## Archivos

| Archivo | Papel |
| --- | --- |
| `3ds-progressive-history.json` (o `history/<id>.json`) | Diario canónico: existencia, orden, archivos y deshacer. Su formato no cambia. |
| `….v3.json` | Extensión subordinada: solo añade datos a entradas del diario. Se crea con la primera operación descrita. |
| `.progressive-blobs/<SHA-256>` | Contenidos incorporados, verificados por su huella. |

La entrada del diario se escribe en su forma normalizada de siempre (sin `Seed` en las randomizaciones). La semilla usada queda solo en la extensión.

## Contrato

- Cada registro enlaza por identificador de entrada y por `EntrySha256`, calculado con la codificación `drc-entry-1` (orden de campos y longitudes explícitos; no depende de la sangría ni del orden de propiedades). `Section` queda fuera porque las versiones que no la conocen la descartan.
- Operación: `OperationId` (definición), `ApplicationId` (ejecución), `InstanceId` (siempre nuevo), tipo y versión de algoritmo del registro central, configuración con huella `drc-json-1`, semilla, dependencias, precondiciones, contenidos incorporados, cobertura y reproducción.
- Semillas: `legacy-int32` conserva cualquier `Int32`, también negativos. `dr-seed-1` usa una semilla maestra de 64 bits como texto decimal y valores de 32 bits no negativos; su derivación no está implementada aún. Identidades distintas no garantizan semillas distintas.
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

`--history-v3-only` (sintética, en CI). No hay comprobación en juego: no cambia datos del juego.
