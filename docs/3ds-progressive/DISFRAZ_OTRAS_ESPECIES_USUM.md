# Habilidades especiales · Disfraz en otras especies (Ultra Sol / Ultra Luna)

Opción experimental de «Mecánicas y CRO», desactivada por defecto: un Pokémon distinto de Mimikyu con la habilidad Disfraz anula el primer golpe que recibe en cada combate, **sin cambiar de forma ni de aspecto**. Mimikyu funciona como siempre. **No asigna Disfraz a nadie.**

## Mecanismo

En Gen7, «Disfraz intacto» es que Mimikyu esté en la forma 0 o 2, y romperlo es un cambio a la forma 1 o 3. Por eso quitar la comprobación de especie, como en las referencias antiguas, cambia a otras especies a formas reales o inexistentes (por ejemplo, Pikachu → Pikachu con gorra).

La opción engancha los cuatro manejadores de Disfraz de `Battle.cro` (`0xD8DA8` rotura; `0xDE078`, `0xDE118`, `0xDE530` comprobaciones previas):

- **Mimikyu (778):** vuelve al código original de cada manejador.
- **Otras especies:** «roto» = bit 15 del campo de 16 bits del Pokémon de combate en `+0x1C`. En la rotura se activa el bit, el daño queda en 0 y aparece el mensaje del señuelo (`0x168`). **No hay evento de cambio de forma**, y tampoco el segundo mensaje de Mimikyu.

### Por qué el bit 15 es seguro (análisis de `Battle.cro`)

- **Qué guarda el campo:** los bits 0–4 son la forma original; los bits 5–8 son banderas; los bits 9–15 son un campo declarado de 7 bits que **ningún código lee**.
- **Ciclo de vida:**
  - el constructor del Pokémon de combate (`0x7E784`) lo pone a 0;
  - la preparación desde el equipo al empezar el combate conserva los bits 8–15;
  - el cambio de forma solo escribe el bit 8 (0/1).

  Resultado: persiste al retirar y volver a sacar y al debilitarse y reanimarse; es de cada Pokémon (también en dobles), y desaparece con el combate.
- **Transformación:** copia el campo del objetivo sobre el Pokémon que se transforma. Mientras dura, Disfraz no actúa (los manejadores exigen el bit 5 apagado).

### Reserva de espacio

El bloque (240 B de rutina + marcador de 16 B + 8 B de guarda) se reserva con `CroPatchSession.TryAllocateCode`, como Mega Ability Sync. Toma un tramo libre del relleno ejecutable tras el código y solo amplía el segmento si no hay sitio.

En un `Battle.cro` original queda en `0xFC980`, sin cambiar el tamaño del archivo. Con Player Level Caps instalado antes, se coloca sin pisar ni mover la rutina que Level Caps guarda en ese relleno. Esto se corrigió durante el desarrollo: la reserva «relocatable» la desplazaba.

Retirar restaura las cuatro instrucciones originales y deja el bloque desactivado, que se reutiliza al reinstalar. Deshacer desde el historial restaura los bytes exactos.

| Perfil | Title ID | Archivo |
|---|---|---|
| Ultra Sol | `00040000001B5000` | `Battle.cro` `334AB920…` (el mismo en los dos juegos), por anclas: los 4 manejadores y las 5 funciones del juego que llama la rutina |
| Ultra Luna | `00040000001B5100` | ídem |

## Integridad CRO/CRR asistida

Disfraz exige que los hashes internos de `Battle.cro` correspondan a su contenido y que `static.crr` tenga exactamente una entrada para él. Hasta HOTFIX-03, Player Level Caps, Mega Ability Sync y Persistent Items (Gen7) escribían `Battle.cro` sin actualizar `static.crr`. Si se instalaban antes, Disfraz se bloqueaba con «static.crr no acredita Battle.cro». Las ROM preparadas así, y las recetas antiguas, siguen necesitando esta reparación asistida.

El instalador distingue tres estados:

| Estado | Condición | Resultado |
|---|---|---|
| Correcta | Hashes y entrada al día | Instalación normal |
| Desactualizada y reparable | Solo fallan los hashes de `Battle.cro` o su entrada en `static.crr`. El resto de CRO de RomFS son CRO completos, con hashes internos válidos y acreditados en `static.crr`, sin repetidos. La tabla tiene exactamente un módulo por CRO. | Reparación en memoria con el motor de «Integridad CRO/CRR» (`CroIntegrity.Rebuild` y `RebuildCrr`); después, la inspección completa de Disfraz se repite sobre los bytes reparados |
| Desconocida, parcial o incompatible | Inventario distinto, entradas repetidas, otro CRO sin acreditar, incompleto o con hashes internos desactualizados, cabecera reparada igual a la de otro módulo, cabecera CRO0 ausente o código incompatible tras reparar | Rechazo sin escribir; se indica el motivo |

- **Opt-in explícito.** La opción «Integridad CRO/CRR» (`RepairIntegrity`) está desactivada por defecto. Si está desactivada y la reparación es posible, la vista previa falla e indica que se active. Los guardados de registro la descartan aunque se les pase, y una vista previa durante la reproducción de recetas o Batch con la opción activa se rechaza: nunca reparan en silencio.
- **Vista previa.** Lista los recursos reparados («hashes internos SHA-256» y «entrada de Battle.cro» en `static.crr`). También indica el alcance: solo hashes; la identidad la siguen acreditando el título, las 9 huellas de código, los enlaces y los conflictos.
- **Una sola transacción.** La reparación y la instalación forman una única entrada del historial con los bytes originales. Deshacer restaura exactamente los archivos desactualizados. La propuesta depende del NCCH y de las huellas de los demás CRO. Si cualquiera cambia o aparece un CRO nuevo, caduca. Cancelar o fallar no escribe nada.
- **Sin acreditación de código desconocido.** Recalcular hashes no cambia la decisión sobre el código. Un punto de Disfraz ajeno se rechaza tanto con hashes válidos como desactualizados.
- **Ya instalado (o ya retirado) con integridad desactualizada.** Sin la opción, se rechaza explicando el estado; no es un «sin cambios» silencioso. Con la opción, la propuesta es solo la reparación (`IntegrityOnly`), sin tocar el código, y se deshace igual.
- **Historial V3 y Global Template.** La entrada registra el permiso (`RepairIntegrity=1`) y los detalles efectivos: `IntegrityRepair` (recursos), `IntegrityBattleHeader` (hash de cabecera anterior → nuevo) e `IntegrityInventory`. La operación V3 se declara con cobertura `partial` y potencial `none`, con el motivo, porque las recetas todavía no reproducen la reparación. Global Template y Batch reproducen Disfraz por registro (solo `Enable`): sobre una ROM desactualizada fallan de forma determinista, sin diálogos ni reparación. Reproducir con reparación queda para la integración de perfiles (P1.4), no para este cambio.

### Cobertura de otros instaladores

- **Cubierto:** Disfraz (USUM).
- **Requieren investigación antes de reutilizar `CroIntegrityAssist`:**
  - Caramelo multiuso: `DllBag.cro` en SM y `Bag.cro` en USUM. Tiene sus propios rechazos «static.crr no acredita…».
  - Mentas USUM: exige el inventario CRR completo de `Bag.cro`.
  - Persistent Items Gen6, Player Caps XY y tiendas: escriben `static.crr` o `.crr` con reglas propias.
  - Multitipo y Sistema Alfa: PR en borrador, fuera de `main`.
- **Integridad preventiva (HOTFIX-03):** Player Level Caps, Mega Ability Sync y Persistent Items (Gen7). Véase la sección siguiente.

### Integridad preventiva (HOTFIX-03)

`CroPreventiveIntegrity` (junto a `CroIntegrityAssist`) aplica `CroIntegrityAssist.Plan` dos veces, sin algoritmo nuevo:

1. **Antes de escribir**, sobre `Battle.cro`, el resto de CRO de su carpeta y `static.crr`. La instalación preventiva solo se hace si la integridad es **correcta**.
2. **Sobre la salida del instalador.** Actualiza los hashes internos de `Battle.cro` y su entrada en `static.crr` (tabla ordenada) en la **misma transacción**. Si cambiara algo fuera de la cabecera de hashes (`0x00–0x7F`), o la salida no pudiera acreditarse, se rechaza sin escribir.

| Estado previo | Resultado |
|---|---|
| Correcta | `Battle.cro` y `static.crr` en una sola entrada de historial. La propuesta depende de las huellas de los demás CRO: si alguno cambia o cambia la lista, caduca. |
| Desactualizada, no acreditada, inventario inválido o sin `static.crr` | **Rechazo sin escribir.** El mensaje remite a «Herramientas ROM · Integridad CRO/CRR». No hay reparación silenciosa ni paso automático al modo heredado. |

- **Sin cambios de comportamiento de las mecánicas.** El código instalado, los rechazos por compatibilidad y las relecturas son los mismos. Una petición que no cambia `Battle.cro` sigue sin escribir nada y no repara.
- **Recetas preventivas sobre integridad desactualizada:** fallan sin escribir, como la instalación manual.
- **Modo heredado frente a preventivo.** Las operaciones nuevas registran `"CroIntegrity": "preventive"`. Lo hacen en el payload de la operación manual (`record` de Mega Ability Sync y Persistent Items, `playercaps`) y en los parámetros del historial. Al reproducir una receta o un perfil, una operación **sin** marcador se ejecuta en modo heredado (`CroIntegrity=legacy`). Escribe byte a byte la salida del patcher histórico (cabecera CRO incluida) con sus controles de compatibilidad originales, aunque la integridad estuviera desactualizada. Un valor desconocido se rechaza al validar. Una receta reproducida en modo heredado vuelve a capturarse sin marcador.
- **Batch y Global Template.** Las acciones `player.level-caps` y `battle.persistent-consumables` del Batch usan sus patchers propios (`Gen7LevelCapPatcher`, `Gen7PersistentConsumablesPatcher`) y no cambian: conservan el comportamiento heredado. Hacerlos preventivos cambiaría el resultado de recetas existentes sin marcador de versión. Queda como decisión para la integración de perfiles (P1.4). La parte de Global Template que reproduce operaciones manuales sigue la regla del marcador.
- **Historial V3.** Los parámetros `CroIntegrity`, `CroIntegrityUpdate` y `CroIntegrityInventory` pasan a `Parameters`. Los de Player Level Caps también pasan a `Settings`, junto con el payload.

### Integridad preventiva de los editores de CRO (INTEG-CRO-04)

El mismo motor cubre los editores que escriben CRO. No hay un segundo sistema de integridad: `CroPreventiveIntegrity.Prepare` acepta varios CRO del mismo inventario, planifica cada uno con `CroIntegrityAssist.Plan` contra los demás y reconstruye `static.crr` una sola vez. Con un solo CRO, el resultado es el de HOTFIX-03.

| Editor | Archivos de la transacción |
|---|---|
| Regalos, iniciales y estáticos Gen6 (X/Y, ORAS): edición y randomización | `DllField.cro`; `DllPoke3Select.cro` solo si cambia un inicial; `static.crr` |
| Tiendas y BP Gen7 (SM, USUM): ediciones, presets, randomización, precios BP, compras únicas y mentas | `Shop.cro`, `static.crr` y los archivos propios de cada preset (objetos, textos) |
| Tutores USUM: movimientos, precios BP y sincronización con `code.bin` | `Shop.cro`, `code.bin` y `static.crr` |

- **Mismas reglas que HOTFIX-03.** Integridad previa correcta o rechazo sin escribir (desactualizada, no acreditada, inventario incompatible o sin `static.crr`). Solo cambia la cabecera de hashes de los CRO escritos. Un CRO que no cambia no se escribe. La propuesta depende de las huellas de los demás CRO y de la lista del inventario.
- **Modo.** Una operación nueva del editor es preventiva. La receta lo registra en `record` (estáticos Gen6), `shops7` y `tutors7`. Una receta **sin** marcador se reproduce en modo heredado: los bytes que el editor escribía antes, sin tocar `static.crr` (las tiendas SM ya rehacían los hashes de `Shop.cro`; las compras únicas USUM conservan su reconstrucción completa de `static.crr`).
- **Batch, Global Template y perfiles.** Las reproducciones que no registran el modo (secciones nativas de estáticos, tiendas y tutores, validaciones de Batch y finalizadores de mentas y compras únicas) siguen en modo heredado hasta P1.4.
- **Historial V3.** Además de los parámetros de HOTFIX-03, las operaciones capturadas (`statics.randomize`, `shops.*`, `tutors.randomize`) guardan `CroIntegrity` en su configuración y acreditan los demás CRO como lecturas.
- **Validación jugable (08-12-2026).** El propietario aprobó las dos candidatas preparadas con `--cro-editors-candidates`, con todas sus comprobaciones jugables:
  - Pokémon Y, SHA-256 `74496B02C62AC95BF006404BA1B6AEAF5136670FFCCD17F4FCD2BFED67A621F6`: iniciales de Kalos y Kanto editados con su selector, y regalos y estáticos randomizados.
  - Pokémon Ultra Luna, SHA-256 `3756EA5215E849D9B0097DEFEB2A737EC0016F4475565669A1F4D77B20A8DC76`: Player Level Caps y Persistent Items (HOTFIX-03), mentas, tiendas y BP randomizadas con mentas, compras únicas, tutores randomizados a 1 PB y Disfraz (HOTFIX-02).

  En ambas, la integridad CRO/CRR era correcta antes de reconstruir sin ninguna reparación, y la reextracción de la imagen coincide con el proyecto archivo por archivo. La aprobación cubre esas dos imágenes y sus secuencias. No se extiende a X, Rubí Omega, Zafiro Alfa, Sol, Luna ni Ultra Sol, ni a Global Template, Batch o perfiles, que siguen en modo heredado hasta P1.4.

## Pruebas

- **Juego (propietario, 25-11-2026):** prototipo con exactamente esta rutina, «se comporta perfectamente» en US y UM. La pantalla negra al salir del combate la causaba un truco anti-ghosting de otra versión del juego, ajeno al parche.
- `--disguise-only` (CI): 23.
  - Destinos de la rutina en cualquier posición, rechazos, editor sin escritura y Sol/Luna no ofrecido.
  - Clasificación de integridad con CRO sintéticos: correcta, CRR desactualizado, hashes internos desactualizados, inventario inválido, entradas repetidas, otro CRO sin acreditar, otro CRO incompleto o con hashes desactualizados, cabecera reparada duplicada, tabla rota, no CRO e idempotencia.
- `--disguise-real <RomFS US> <RomFS UM> <ExeFS UM>` (copias reales, en memoria y proyectos temporales): 49.
  - Instalación, doble instalación, retirada, reinstalación con el mismo bloque y punto ajeno.
  - **Player Level Caps y Mega Ability Sync en los dos órdenes**, y Persistent Items instalable.
  - Editor: historial, deshacer exacto y Global Template.
  - **Integridad asistida** con el inventario CRO completo de UM:
    - Caso de partida: `Battle.cro` con Mega Ability Sync y `static.crr` sin actualizar.
    - Sin reparación silenciosa (opción desactivada, `Save` con la opción o reproducción de recetas), vista previa sin escritura y cancelación.
    - Historial V3 con permiso y detalles, sin reproducción exacta declarada.
    - Disfraz ya instalado con integridad desactualizada: rechazo sin permiso; con permiso, solo reparación y deshacer exacto.
    - Caducidad por otro CRO o por inventario, fallo con `static.crr` bloqueado sin escritura parcial y una sola entrada de historial.
    - Resultado acreditado sin tocar otros CRO, idempotencia y deshacer exacto.
    - Hashes internos desactualizados, código ajeno con hashes válidos y desactualizados, e inventario inválido.
- `--disguise-integrity-probe` y `--disguise-integrity-rebuild` (copias reales, no CI): candidata jugable de HOTFIX-02 en Ultra Luna. Mega Ability Sync deja `static.crr` desactualizado; Disfraz se niega sin permiso y luego repara e instala. El escenario de combate da Disfraz a los iniciales, a Pikipek y a Yungoos. La reconstrucción se reextrae byte a byte.
- `native/3ds/disguise-usum/generate.py --check` (CI): la plantilla coincide con `disguise.s` y con el prototipo validado.

## Estado

- **Confirmado en juego por el propietario (25-11-2026)** con el mod generado por el instalador definitivo (rutina en `0xFC980`), en Ultra Sol y Ultra Luna.
- Sin detallar por separado: golpes múltiples, Rompemoldes, dobles con dos usuarios de Disfraz y Transformación.
- **Integridad CRO/CRR asistida (HOTFIX-02): aceptada en juego en Ultra Luna por el propietario (07-12-2026), 8 de 8.**
  - **Candidata:** `PokemonUM-HOTFIX02-candidata.3ds`, SHA-256 `DC66FD2E913E055289BAA53B40CDA82011700243532C22CF9A33C279AD5213ED`.
  - **Cómo se preparó:** Mega Ability Sync se instaló antes con su servicio y luego se repararon la integridad y se instaló Disfraz en la misma operación. El escenario daba Disfraz a los iniciales, a Pikipek y a Yungoos.
  - **Aprobado:**
    - inicio;
    - primer golpe dañino anulado;
    - daño normal después;
    - inicial de Tilo;
    - sin cambio de forma;
    - Pokémon salvajes;
    - reactivación en el combate siguiente;
    - sin cuelgues ni pantallas negras.
  - **Mega Ability Sync en esa candidata:** solo conservación técnica (rutina instalada tras la reparación y reextracción byte a byte). No hay nueva prueba por enlace.
  - **Ultra Sol:** sin aceptación jugable de este cambio.
    - **Corrección (07-12-2026):** la extracción usada entonces como «US» resultó ser una copia de Ultra Luna (cabecera NCCH `…1B5100`, `Battle.cro` y `code.bin` idénticos). Por tanto, las comprobaciones «US» de HOTFIX-02 se hicieron sobre Ultra Luna.
    - La validación técnica real de Ultra Sol (NCCH `00040000001B5000`) se repitió el 07-12-2026: `--disguise-real` 49/49.
- **Integridad preventiva (HOTFIX-03): aceptada en juego en Ultra Luna por el propietario (07-12-2026), 8 de 8.**
  - **Candidata:** `PokemonUM-HOTFIX03-candidata.3ds`, SHA-256 `028AB0025A0EFE499E676E6DE61E71A731DF0D6A55D22FF2DC261FB43C2E0E83`.
  - **Cómo se preparó:** con los servicios reales, en este orden: Player Level Caps (primer límite Nv. 6), Mega Ability Sync, Persistent Items y Disfraz, este último sin reparación asistida.
    - Tras cada paso, la integridad CRO/CRR estaba completa.
    - Escenario: Disfraz en los iniciales, Pikipek y Yungoos, y Baya Aranja equipada en los iniciales.
    - Reextracción: 750 archivos idénticos.
  - **Aprobado:** 8 de 8 comprobaciones jugables de las instrucciones de la candidata. Level Caps, Persistent Items y Disfraz funcionan, sin regresiones jugables observadas.
  - **Ultra Sol:** solo validación técnica sobre la extracción real de Ultra Sol (NCCH `…1B5000`): `--cro-preventive-real` 95/95. Sin prueba jugable.
  - **Mega Ability Sync:** conservación técnica (instalado y acreditado en la candidata y en la reextracción). Sin nueva prueba por enlace.
