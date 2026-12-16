# Historial V3: matriz de captura (Nintendo 3DS)

Estado de la captura en el historial. **Captura no significa reproducción**: ninguna operación está verificada. Desde P1.4-C3, Profile V2 ejecuta los batch de movimientos y Pokémon, evoluciones, movimientos huevo, Level Up, entrenadores y salvajes ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Ejecutores principales»). Desde P1.4-C4 ejecuta además MT/MO, tutores, tiendas, intercambios de Gen6, estáticos y Totem, objetos de campo y Pickup («Editores secundarios»). Desde P1.4-D1 ejecuta las ediciones manuales (`record.edit`, salvo instalaciones de combate, mecánicas nativas y aprendizajes sin orden registrado) y `records.without-megas` («Ediciones manuales»). Desde P1.4-D2 ejecuta los templates («Templates») desde P1.4-D3 las ediciones de mapas salvo las restauraciones («Mapas») y desde P1.4-D4-A la integridad CRO/CRR independiente, aceptar cualquier Pokémon (XY, ORAS), O-Poderes, Shiny Rate y los ajustes Gen7 («Mecánicas nativas»), y desde P1.4-D4-B zonas de captura globales, el recordador USUM, Mega desde el inicio, las clases de entrenadores X/Y, Caramelos Raros (USUM), Disfraz y Multitipo («Parches nativos de jugabilidad»), y desde P1.4-D4-C Player Level Caps, mentas e iconos (USUM; X/Y bloqueadas por experimentales), Persistent Items, Sistema Alfa y Mega Ability Sync («Complementos nativos»); la compra única no tiene ejecutor. «Probada» indica comprobaciones sintéticas (`--history-capture-only`), sin ROM ni juego.

Cobertura: **C** completa · **P** parcial con diagnóstico · **L** local, no exportable · **N** no reproducible, con motivo. Capacidad: potencial máxima (`exact`, `seeded`, `rules`, `none`). — indica que el editor no existe en ese juego.

Semilla **dr-seed-1**: la acción directa del editor es una operación `dr-seed-1` aislada (`scoped`), con maestra e identidad propias ([SEMILLAS_DR_SEED_1.md](SEMILLAS_DR_SEED_1.md)). Sus reproducciones desde recetas, plantillas o Batch conservan su semilla `legacy-int32` y no se capturan como operaciones del editor.

| Módulo | XY | ORAS | SM | USUM | Probada en | Cobertura | Semilla | Dependencias registradas | Capacidad | Limitaciones |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Batch de movimientos / Metrónomo | sí | sí | sí | sí | XY, USUM | C | dr-seed-1 / ninguna | movimientos | exact | |
| Batch de Pokémon (randomizar) | sí | sí | sí | sí | XY, USUM | C | dr-seed-1 | Personal, código, CSV | seeded | tablas de sesión |
| Pokémon: modificar / habilidades atrapantes | sí | sí | sí | sí | XY, USUM | C | ninguna | Personal, código, CSV | exact | |
| Evoluciones | sí | sí | sí | sí | XY, USUM | C | dr-seed-1 / ninguna al quitar intercambios | evoluciones, Personal | seeded / exact al quitar intercambios | |
| Movimientos huevo | sí | sí | sí | sí | XY, USUM | C | dr-seed-1 | huevo, Personal, movimientos | seeded | |
| Level Up | sí | sí | sí | sí | XY, USUM | C | dr-seed-1 / ninguna (Metrónomo) | learnsets, Personal, movimientos | seeded / exact | |
| Entrenadores | sí | sí | sí | sí | XY, USUM | C (template incorporado) | dr-seed-1 | equipos, tablas leídas, código; en Gen6, tablas instaladas leídas como `external:` (evidencia, P1.4-E) | seeded | |
| MT/MO | sí | sí | sí | sí | XY, ORAS, USUM | C; SM/USUM parcial si solo sincroniza texto (avisado) | dr-seed-1 / ninguna (presets) | código, movimientos | seeded | SM sin fixture propia |
| Tutores | — | sí | — | sí | ORAS, USUM | C | dr-seed-1 / ninguna (precios) | código, tienda | seeded | |
| Compatibilidad MT y tutores | sí (MT) | sí | sí (MT) | sí | XY, ORAS, USUM | C | ninguna | Personal, learnsets, evoluciones | exact | |
| Tiendas | sí | sí | sí | sí | XY, ORAS, SM, USUM | C; P si filas reordenadas o desplazadas o preset interrumpido | dr-seed-1 (Gen7: un flujo por paso) / ninguna (presets) | objetos, mentas | seeded | |
| Compra única | — | — | — | sí | sin fixture: exige el ejecutable verificado (se prueba el rechazo) | C | ninguna | tienda | rules | captura sin comprobar |
| Intercambios | sí | sí | en estáticos | en estáticos | XY, ORAS | C | dr-seed-1 / ninguna (habilitar) | Personal | seeded | habilitar sin sortear (`trades.accept-any`): ejecutor en XY y ORAS (P1.4-D4-A); la variante USUM del editor de estáticos, ejecutor (P1.4-D4-D) |
| Estáticos y Totem | sí | sí | sí | sí (Totem) | XY, ORAS, SM, USUM | C | dr-seed-1 / ninguna (topes Totem, regalos BST) | Personal, movimientos, learnsets | seeded | tablas de sesión |
| Salvajes (template Wild en Gen7) | sí | sí | sí | sí | XY, ORAS, SM, USUM | C | dr-seed-1 | Personal, zonas | seeded | |
| Objetos de campo | sí | sí | sí | sí | XY, ORAS, SM, USUM | C (template incorporado) | dr-seed-1 | scripts, código, mentas | seeded | |
| Pickup | sí | sí | sí | sí | XY, ORAS, SM, USUM | C | dr-seed-1 | tabla, mentas | seeded | |
| Ediciones manuales (Pokémon, movimientos, evoluciones, learnsets, entrenadores, encuentros, objetos, tipos) | sí | sí | sí | sí | XY, ORAS, SM, USUM (tipos: XY) | C | no | precondiciones por registro (relativas); huellas de lectura (absolutas) | exact (absolutas) / rules | `after-random` por registro en movimientos, evoluciones y movimientos huevo con alcance explícito; por archivo en el resto. Instalaciones de combate bloqueadas (sin título) |
| Mapas: NPC, orientación, enfermera, zonas de captura | sí | sí | — | sí | XY, USUM (capturas también ORAS) | C | no; dr-seed-1 al generar hierba X/Y | registros afectados | exact | NPC Gen6: precondición de zona completa; ejecutor en Profile V2 (P1.4-D3); capturas experimentales bloqueadas |
| Recordador de movimientos | sí | sí | — | — | instrucción sintética | C | no | zona, modelos, plantilla | exact | aplicar requiere un título real; ejecutor en Profile V2 (P1.4-D3), bloqueado si el proyecto necesita reparar CRO/CRR (sin autorización registrada, D4-D) |
| Hierba visible | — | — | — | sí | USUM | C | no | bloques | exact | ejecutor en Profile V2 (P1.4-D3) |
| Restauraciones de mapas | — | — | — | sí | USUM | N | no | registros | none | respaldo local; se omite con su edición si el diario lo acredita (P1.4-D3) |
| Player Level Caps | sí | según juego | según juego | sí | clasificación | C | no | bytes afectados | exact | sin fixture de captura con servicio; ejecutor en Profile V2 (P1.4-D4-C): USUM con la tabla registrada; X/Y solo originales acreditados |
| Mentas e iconos | sí | — | — | sí | clasificación | C | no | bytes afectados | exact | sin fixture de captura con servicio; ejecutor (P1.4-D4-C) solo USUM, iconos desde imágenes locales fijadas; X/Y bloqueadas (experimentales) |
| Persistent Items | sí | — | — | sí | XY (servicio), USUM (clasificación) | C | no | bytes afectados | exact | ejecutor (P1.4-D4-C); X/Y solo originales acreditados |
| Multitipo, Shiny Rate, integridad CRO | según juego | según juego | según juego | sí | servicio | C | no | bytes afectados | exact | Shiny Rate (aplicar y restaurar) e integridad CRO/CRR: ejecutor en Profile V2 (P1.4-D4-A); Multitipo (USUM, instalar y retirar): ejecutor (P1.4-D4-B) |
| Disfraz, Sistema Alfa, Mega Ability Sync, O-Poderes, Caramelo, zonas de captura, recordador USUM, Mega desde el inicio, obediencia, clases de entrenadores | según juego | según juego | según juego | según juego | clasificación | C | no | bytes afectados | exact | payloads acreditados por sus propias suites; O-Poderes y obediencia (con la pista del Ultraviaje): ejecutor en Profile V2 (P1.4-D4-A); zonas de captura (XY, ORAS, por `ManifestSHA256`), recordador USUM, Mega desde el inicio (USUM), clases de entrenadores (X, Y), Caramelo (Ultra Sol, Ultra Luna; Rubí Omega bloqueado hasta P1.4-E) y Disfraz: ejecutor (P1.4-D4-B), con la reparación asistida solo si la operación registró su autorización (P1.4-D4-D); Mega preventiva sin registro, bloqueada; Sistema Alfa y Mega Ability Sync sin ejecutor; Sistema Alfa y Mega Ability Sync (USUM): ejecutor (P1.4-D4-C) |
| Recetas CRO externas | según juego | según juego | según juego | según juego | clasificación | N | no | bytes afectados | none | contienen bytes del juego |
| Templates CSV (movimientos, evoluciones) | sí | sí | evoluciones | sí | XY, USUM | C, también el CSV incluido | no | CSV incorporado | exact | ejecutor en Profile V2 (P1.4-D2); el balance incluido no existe en SM |
| Templates del estudio | sí | sí | sí | sí | XY, USUM | C solo con su cierre y todas sus partes; sin condiciones intermedias contradictorias (`block-precondition`); cada parte conserva las lecturas que describió su editor, y solo las del estado inicial pasan a `inputs` | propia | plantilla incorporada | seeded | ejecutor en Profile V2 (P1.4-D2); tiendas Gen7 (con el modo CRO registrado por las partes que escribieron un CRO) y BattlePatch de código: ejecutor (P1.4-D4-D) |
| Global Template | sí | sí | sí | sí | XY, USUM (motor: USUM) | C; P si el filtrado omite algo | global | receta filtrada | seeded | semántica heredada |
| Textos y diálogos | sí | sí | sí | sí | USUM | L | textos aleatorios | ninguna con contenido | none | |
| GARC Shuffler | sí | sí | — | — | ORAS | L | propia | ninguna | none | |
| Imágenes de título, MOFLEX, SMDH, recursos | sí | sí | sí | sí | XY imágenes; MOFLEX por clasificación | L | no | ninguna | none | MOFLEX requiere herramientas externas |
| Restauración de archivos | sí | sí | sí | sí | clasificación | L | no | ninguna | none | |

## Garantías comunes

- Un cambio guardado sin operación descrita, parcial, local o no escrito en la extensión se avisa una vez por causa y queda en el diagnóstico del historial y de su exportación.
- El inventario de puntos de escritura está en el código y una comprobación falla si aparece un archivo o un identificador de acción sin clasificar.

## Pendiente

- Equivalencia entre tablas en memoria y en disco de las operaciones `dr-seed-1`.
- `after-random` por registro. Las precondiciones de NPC Gen6 siguen siendo de zona completa (decisión de P1.4-D3, ver PROFILE_V2.md, «Mapas»).
