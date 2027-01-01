# Runner de pruebas de 3DS.Progressive.Tests

`--rom-extraction-only` ejecuta las comprobaciones sintéticas de RomFS, ExeFS, NCCH/NCSD y BLZ: relectura y SHA-256, archivos y nombres físicos, límites, rechazo de entradas dañadas y ausencia de escritura en la fuente. Está registrado en `RunnerCatalog.cs` y CI; no usa ROMs comerciales ni ejecuta un emulador.

`3DS.Progressive.Tests` es un **ejecutable con runner propio**. No usa MSTest ni xUnit, así que `dotnet test` no ejecuta sus comprobaciones. La fuente de verdad es `3DS.Progressive.Tests/Program.cs`: este catálogo se generó a partir de ese archivo el 29/10/2026 y puede quedar desfasado. Si una opción no aparece aquí, buscarla en `Program.cs`.

## Uso

`--gen6-persistent-items-only` comprueba perfiles sintéticos X/Y independientes, las dos condiciones ARM, firmas y hashes, rechazo de estados parciales y cambios externos, propuestas congeladas, dependencias, historial/deshacer y convivencia en ambos órdenes con tabla de tipos y Escudo Real. Conserva las regresiones del nombre físico `DllBattle.cro` y el rechazo de X/Y por el servicio USUM. `--gen6-persistent-items-ui-only` verifica fuera de pantalla el diagnóstico incompatible y el ciclo vista previa/aplicar/retirar de la vista WPF con perfiles sintéticos explícitos. Ambas suites se ejecutan en CI y no sustituyen pruebas jugables.

`--xy-integration-only` comprueba sin datos comerciales el parche de Player Level Caps X/Y (reconocimiento todo o nada, normalización exacta, instrucciones desconocidas, arena ocupada, instalaciones parciales y tablas inválidas), los umbrales de amistad como edición tipada, la sincronización con Trainer Level Caps, el contrato de la acción `xy.player-level-caps` en recetas y la restauración de clases (solo el byte de clase). También corre en `--synthetic-only` (CI). Las pruebas con archivos reales están en `--xy-integration-probe` y `--xy-curve-probe`.

`--gen6-mints-only` comprueba la política de las 21 naturalezas, filtros, dependencias, Global/Batch bloqueados para producción y conservación de campos desconocidos. Incluye parche ARM y perfiles X/Y sintéticos independientes, firmas, estados parciales/externos, idempotencia, propuestas alteradas, carreras, transacciones, rollback, historial y reapertura. También verifica la conversión BCLIM específica de X/Y, las 21 referencias gráficas, la conservación de las imágenes originales, la instalación parcial, fuentes/texturas modificadas y el deshacer independiente de los iconos. Los fixtures no contienen datos comerciales; la suite no demuestra funcionamiento jugable ni acreditación de otras revisiones. Los replays privados y el candidato se documentan en [MENTAS_GEN6_XY_CANDIDATO.md](MENTAS_GEN6_XY_CANDIDATO.md). Se ejecuta en CI.

`--nds-trainers-only` comprueba lectura y edición manual de entrenadores, conversión de formatos, conservación de datos, rebuild/reapertura y replay de recetas históricas y nuevas (fixtures Gen4/Gen5). Se incluye en `--nds-only`.

`--nds-trainers-probe <salida nueva> <rom>…` ejecuta el mismo flujo con copias privadas de los perfiles soportados. Requiere un entrenador con movimientos/objetos explícitos y otro sin ellos; solo lee las fuentes y conserva las salidas aisladas. No prueba jugabilidad.

`--usum-mint-icons-only` ejecuta las pruebas sintéticas de conversión, descarga/caché con HTTP simulado y ciclo de instalación/historial/deshacer de iconos en US/UM. No descarga gráficos comerciales. Se ejecuta en CI.

`--usum-mint-icons-real-copies <salida nueva> <Ultra Sol fase 1> <Ultra Luna fase 1>` descarga las fuentes fijadas de PokéAPI y crea copias privadas nuevas para instalar, reabrir, deshacer y reinstalar, conservando tiendas y otros archivos. Nunca edita los orígenes. `--usum-mints-rebuild` también comprueba los iconos tras la reextracción si estaban reconocidos en el proyecto de entrada. Estas comprobaciones no acreditan la imagen dentro del emulador.

`--mart-selector-only` verifica con controles WPF reales fuera de pantalla y Shop.cro sintético la búsqueda de las 21 mentas, selección con Enter y un clic, actualización inmediata, salida de celda, cambio de tienda, vista previa, guardado transaccional y reapertura de tiendas normales y BP. También se incluye en `--rebuild-marts-ui-only` (CI).

`--mart-selector-usum-copy <Shop.cro USUM privado>` ejecuta ese recorrido sobre una copia desechable del archivo indicado, con el resto de datos sintéticos. Lee el origen sin modificarlo; no distribuye datos comerciales ni valida el efecto de las mentas dentro del juego.

`--usum-mints-rebuild <proyecto con mentas> <imagen 3DS nueva> <carpeta nueva de reextracción>` hace una única reconstrucción Full3DS, verifica todos los archivos reextraídos byte a byte y comprueba que el parche siga reconocido. Solo se usa con copias privadas; no valida una partida en el emulador.

`--usum-mints-only` ejecuta el mapa de 21 mentas, bolsillos, rechazo de títulos/huellas/hooks/colisiones, textos sin pérdidas, preparación, transacción con fallo inyectado, historial, reapertura, idempotencia y deshacer con fixtures sintéticos. `--usum-mints-ui-only` verifica fuera de pantalla la advertencia, instalación bloqueada sin propuesta y navegación al editor de tiendas existente. `--usum-mints-arm-fixtures <carpeta>` genera CRO sintéticos para `native/3ds/nature-mints/verify_arm.py`; no contienen datos de juegos. `--usum-mints-real-copies <salida nueva> <Ultra Sol extraído> <Ultra Luna extraído>` copia exclusivamente RomFS/ExeFS y cabeceras necesarias, instala y deshace en las copias, guarda las 21 mentas en una tienda, comprueba precios y fuentes intactas. Requiere material privado; no se ejecuta en CI ni modifica las fuentes. Los resultados jugables se registran aparte según [fase 1](MENTAS_GEN7_USUM_FASE1.md).

`--usum-mints-compatibility-probe <code.bin US reconocido> <code.bin UM reconocido> <Bag.cro original reconocido>` lee dependencias privadas sin modificar las fuentes. Comprueba originales, combinación de tipos/obediencia/MT/shiny, rechazo preciso de cambios en las seis entradas nativas, auxiliares, descriptores y tablas de naturaleza/bloques PK7; acepta cambios ajenos en código, tablas y datos. Verifica instalación/reapertura/deshacer y archivos ajenos. Usa objetos y textos sintéticos: no equivale a una ROM completa ni a una prueba jugable.

`--rerandomize-cycle-probe <carpeta nueva de salida> <imagen .3ds/.cxi reconstruida> [<Global Template>]` extrae la imagen, la abre, edita un entrenador, reconstruye un Trimmed .3DS y lo vuelve a extraer dos veces. En el segundo ciclo puede volver a aplicar un Global Template, edita otro entrenador y randomiza un tercero. Exige que las extracciones coincidan byte a byte con el proyecto editado, que los cambios se acumulen y que se mantengan la identidad NCCH y el estado de las mentas. La imagen de origen no cambia y todo se escribe en la salida nueva. Si falla, guarda la etapa y la excepción completa en `cycle-failure.txt`. Usa copias privadas, no ejecuta el juego. Documentación: [REEXTRACCION_3DS_CXI.md](REEXTRACCION_3DS_CXI.md).

`--usum-mints-project-regression <proyecto USUM privado> <copia nueva de salida>` copia los archivos reales de RomFS/ExeFS y las cabeceras a una salida nueva y separada. En un proyecto sin mentas exige preparación, instalación, reapertura, historial y deshacer exacto de los archivos, preservando lo ajeno; en uno ya instalado comprueba reconocimiento. Contrasta las fuentes antes/después y no escribe en ellas. No ejecuta el juego ni reconstruye una ROM.

`--definitive-game-data-profile-fixtures <carpeta nueva o vacía>` produce documentos del exportador real para ausencia, aplicación, modificaciones y deshacer de procedencia histórica de perfiles. `--definitive-game-data-only` también verifica la procedencia sin escrituras, secciones realmente confirmadas, ediciones posteriores, deshacer, historial antiguo/corrupto y coexistencia con caps.

`--definitive-game-data-only` verifica el exportador USUM con GARC y textos sintéticos: datos guardados, deshacer, lectura actual pese a cachés antiguas, formas, evoluciones vacías, identidad, destinos, privacidad y acceso WPF. También comprueba el bloque opcional `playerLevelCaps` que emite el exportador (estados installed, not-detected, unsupported, inconsistent y legacy-format con Battle.cro y code.bin sintéticos; vista previa, deshacer, Batch y Global Template sin aplicar) y que el ejemplo sintético coincide con el catálogo y la tabla de runtime de Player Level Caps (el esquema y la compatibilidad con Tracker se comprueban con `tools/contracts/check_definitive_game_data.py`). No usa ROMs reales. `--definitive-game-data-fixture <json>` exporta un JSON sintético nuevo para comprobar interoperabilidad con Tracker. `--definitive-game-data-caps-fixtures <carpeta>` exporta un documento sintético por estado de `playerLevelCaps` para `check_definitive_game_data.py --producer`. La suite de datos se incluye también en la regresión general; no se distribuyen datos extraídos.

`--mega-diagnostic-only` verifica el diagnóstico de solo lectura de las habilidades de las megaevoluciones (USUM) con una tabla Personal sintética: formas detectadas, dependencia de la ranura, huella, texto del informe, ausencia de escritura, rechazos y disponibilidad en Herramientas ROM; y la comparación entre dos jugadores a partir de dos exportaciones de datos (diferencias, simetría, archivos intactos y rechazos que indican cuál de los dos archivos falla).

`--mega-ability-sync-only` verifica Mega Ability Sync (USUM) con un modelo de dos juegos con tablas distintas y con módulos sintéticos: reglas del dato añadido al equipo, los dos papeles invertidos, un solo lado con parche, protocolos distintos, instalación, relectura, retirada, conflictos, convivencia con Player Level Caps y Persistent Items, el editor con historial y la sustitución de la primera rutina publicada (165 comprobaciones). `--mega-ability-sync-real <RomFS> <ExeFS>` repite la instalación y la retirada sobre copias en memoria de una extracción real, que solo se lee; no forma parte del CI. Ninguna de las dos ejecuta un combate.

`--stable-polish-only` verifica, fuera de pantalla, las correcciones de interfaz de la estable 1.0.0 (ver [PULIDO_ESTABLE_1.0.0.md](PULIDO_ESTABLE_1.0.0.md)): en MT y tutores USUM, con un `Shop.cro` sintético de 67 tutores, que las acciones del proyecto y las opciones de receta están en grupos distintos, que las casillas de receta no cambian filas ni archivos, que «0 BP» solo cambia precios y «Randomizar movimientos» solo movimientos, y que la vista previa y «Aplicar» guardan precios con historial; la preferencia de modo con una carpeta de estado aislada (`PROGRESSIVE_STATE_DIR`), reinicio simulado, cambio desde Inicio, vista guiada y preferencia inválida; Inicio con una sola apertura universal; contraste WCAG AA de Inicio, de la ventana y del diálogo «Abrir proyecto»; que Deshacer recarga el proyecto, permanece en Historial y conserva el mensaje; la tarjeta de Mega Ability Sync (solo USUM, estado sin escribir) y la ruta recibida al iniciar (una sola ruta existente). Con `PROGRESSIVE_UI_CAPTURE_DIR` guarda capturas. 44 comprobaciones; en CI.

`--optional-templates-only` verifica que el balance Eris-Ultranova es un paquete opcional (ver [PLANTILLAS_OPCIONALES_ERIS.md](PLANTILLAS_OPCIONALES_ERIS.md)): los templates incluidos de movimientos y estadísticas no tienen filas activas; el paquete conserva el balance anterior (Gen7 con Cerrojo Feérico, Gen6 igual a las filas que antes estaban en el código, Slaking); un asset de una receta antigua solo se resuelve en el paquete con el mismo SHA-256; Template Studio no ofrece balance incluido y enumera las mecánicas de combate antes de aplicar; randomizar movimientos, Metrónomo y randomizar Pokémon no leen ningún CSV ni modifican `Battle.cro` en XY, ORAS, SM y USUM; un CSV elegido sin la casilla de mecánicas solo cambia datos. Fuera de pantalla: Batch empieza sin template, sin botón de balance incluido y con las mecánicas desmarcadas; sin CSV no hay vista previa ni se registra un balance implícito en la receta; una receta anterior conserva su balance. Datos sintéticos; ninguna prueba en juego.

`--patch-capability-only` verifica el informe de capacidades de Player Level Caps (solo lectura): estado de cada punto de enganche, nivel (verificada, compatible por adaptación, conflicto, no acreditada), simulación de la instalación, acuerdo con el instalador, transacción fallida, deshacer y la vista WPF fuera de pantalla.

`--rks-only` verifica Sistema Alfa en otras especies (USUM) y su convivencia con Multitipo: las 4 configuraciones, los dos órdenes de instalación y retirada con bytes exactos, estados parciales y palabras ajenas. `--rks-real <ExeFS US> <ExeFS UM> <RomFS UM> <salida>` repite la matriz con los `code.bin` reales, comprueba mentas, Shiny Rate y Player Level Caps, y los dos editores juntos (historial, deshacer y Global Template), y genera los mods IPS de prueba. Ninguna ejecuta el juego.

`--usum-expansion-only` verifica con tablas sintéticas los juegos ampliados con USUM Expansion: límites leídos de las tablas, rechazo cuando no coinciden, habilidades de nueve bits, sorteos sin huecos, y que los juegos originales conservan sus constantes y listas. Reales, sobre copias:

- `--usum-expansion-real`: recorre la salida de `--seed-matrix-single` y comprueba que ningún ID queda fuera de rango y que aparece contenido nuevo.
- `--usum-expansion-profile`: el perfil de un proyecto ampliado lo reproduce archivo por archivo, y el juego original lo rechaza.
- `--usum-expansion-official`: los perfiles oficiales indicados, adaptados como en el gestor, sobre una copia ampliada.
- `--usum-expansion-patches`: qué responde cada parche de código, solo y encima de los demás. Informa; no acredita.

`--nds-boundless-only` verifica con una ROM sintética el perfil de Boundless Black 2: mapa de especies, habilidades por encima de 255, evoluciones con forma, combates y regalos localizados por instrucción, perfiles, Batch y rechazo entre juegos. Reales, con la ROM solo en lectura:

- `--nds-boundless-real`: todos los randomizadores, relectura, receta repetida y archivos cambiados.
- `--nds-boundless-batch`: un perfil completo y dos lotes iguales.
- `--nds-boundless-officials`: los perfiles oficiales indicados, solos y con cada complemento; exporta, relee y comprueba los ID.

Auditoría de los randomizadores de un mod, con el origen solo en lectura:

- `--mod-audit-options`: cambia cada opción sola, sobre los valores por defecto y sobre «todo activado»; avisa de las que no cambian nada y de las combinaciones que fallan. Las secciones largas se reparten con `Sección/Every=n` (una de cada n entradas) y `Sección/From=a,Sección/To=b` (opciones de la a a la b, desde 0).
- En X/Y y ORAS las dos opciones cubren Evolutions, Trainers y Marts.
- `--mod-audit-apply`: aplica un plan `[{"unit","all","options"}]` con semilla fija y escribe los valores de cada tabla antes y después, para comprobarlos con un lector independiente.
- `--nds-matrix-single`: la misma semilla en cualquier ROM DS admitida, para comparar dos compilaciones por SHA-256.

`--disguise-only` verifica Disfraz en otras especies (USUM): destinos de la rutina, rechazos, editor sin escritura y la clasificación de integridad CRO/CRR asistida con CRO sintéticos. `--disguise-real <RomFS US> <RomFS UM> <ExeFS UM>` instala, retira y reinstala sobre copias reales en memoria, prueba la reparación de integridad CRO/CRR en una sola transacción (vista previa, caducidad, fallo sin escritura, deshacer e idempotencia). `--disguise-integrity-probe <copia UM limpia> <original>` prepara sobre una copia la candidata jugable de HOTFIX-02: Mega Ability Sync, discrepancia CRO/CRR, rechazo sin permiso, reparación con instalación y escenario de combate. `--disguise-integrity-rebuild <copia> <imagen> <reextracción>` la reconstruye y la verifica byte a byte; comprueba Player Level Caps y Mega Ability Sync en los dos órdenes y Persistent Items, y el editor con historial, deshacer y Global Template. Ninguna ejecuta el juego. `--cro-preventive-real <RomFS> <ExeFS>` (US o UM; copias reales en proyectos temporales, no CI) verifica la integridad preventiva de HOTFIX-03 en Player Level Caps, Mega Ability Sync y Persistent Items Gen7. `--cro-editors-only` (CI) verifica INTEG-CRO-04 con CRO sintéticos: el motor de varios CRO (rechazos sin escritura, operación sin cambios, modo heredado), estáticos Gen6, tiendas SM y tutores USUM con historial, caducidad, deshacer y rehacer y recetas con y sin marcador. `--cro-editors-real <RomFS X/Y> <RomFS ORAS> <RomFS Sol/Luna> <RomFS US/UM> <ExeFS US/UM>` (copias reales en proyectos temporales, no CI) repite esas rutas sobre extracciones verificadas, con compras únicas y una secuencia con HOTFIX-02 y HOTFIX-03; tras cada operación, «Integridad CRO/CRR» no tiene nada que reparar. `--cro-editors-candidates <Y extraído> <Ultra Luna extraído> <salida nueva>` (no CI) prepara las candidatas jugables de INTEG-CRO-04 sobre copias de las raíces extraídas: iniciales con su selector, regalos y estáticos en Y; HOTFIX-03, mentas, tiendas, compras únicas, tutores y Disfraz en Ultra Luna. Comprueba la integridad después de cada paso y antes de reconstruir, sin reparación, y hace una reconstrucción Full3DS por candidata, reextraída y comparada con la copia. `-` omite una candidata.
  - Usa la cabecera NCCH real (`HeaderNCCH0.bin` junto a la RomFS).
  - Instalación, retirada, idempotencia, deshacer y rehacer exactos (deshaciendo la entrada «Deshacer» del historial) e integridad correcta tras cada paso.
  - Tres órdenes consecutivos, Disfraz posterior sin reparación y los demás CRO intactos.
  - Rechazo sin escritura con integridad desactualizada, sin `static.crr`, con inventario inválido o con hashes internos desactualizados.
  - Cancelación, caducidad, fallo sin escritura parcial y código incompatible.
  - Recetas y perfiles con marcador, receta preventiva sobre integridad desactualizada (falla sin escribir), receta heredada byte a byte contra el patcher histórico y modo desconocido.

`--hotfix03-candidate-probe <copia UM limpia> <original>` y `--hotfix03-candidate-rebuild <copia> <imagen> <reextracción>` preparan y reconstruyen la candidata jugable de HOTFIX-03: Level Caps, Mega Ability Sync, Persistent Items y Disfraz sin reparación, con integridad completa tras cada paso.

`--multitype-only` verifica Multitipo en otras especies (USUM) con un `code.bin` sintético: 16 bytes escritos, estados, rechazos, retirada exacta y el editor (historial, Global Template, deshacer). `--multitype-real <ExeFS US> <ExeFS UM> <RomFS UM> <salida>` usa copias reales en memoria (perfiles, Shiny Rate, mentas, Player Level Caps en los dos órdenes) y genera los `code.ips` de prueba. Ninguna ejecuta el juego.

`--rare-candy-only` verifica «Caramelos Raros personalizados» (Rubí Omega) con archivos sintéticos y un perfil calculado a partir de ellos: ubicación de la rutina generada, llamadas solo a funciones con huella, rechazos por título, ExHeader, tamaño, funciones nativas, bucle de movimientos, `DllBag.cro` modificado o con hashes desfasados y CRR sin entrada; instalación sin tocar las entradas, rangos escritos, hashes CRO, CRR ordenada, doble aplicación, instalación parcial, conflictos, parche de referencia externo, restauración exacta y el editor (historial, reapertura, vista previa caducada, captura para Global Template). `--rare-candy-real <extracción OR> <salida nueva> [<referencia descomprimida>]` repite instalación y retirada en memoria sobre una copia real que solo se lee. `--rare-candy-project <copia del proyecto> <imagen nueva> <reextracción nueva>` comprueba la convivencia con los editores Gen6 que escriben `code.bin`, deshacer, reproducción desde Global Template, rebuild completo y reextracción. Las dos últimas no forman parte del CI y ninguna ejecuta el juego.

Desde Ultra Sol/Ultra Luna, `--rare-candy-only` incluye además la rutina USUM (destinos en cualquier posición, sin solapamiento con las mentas, rechazos y editor sin escritura). `--rare-candy-usum-real <RomFS US> <RomFS UM> [<Bag.cro del prototipo>]` instala, retira y reinstala en memoria con los archivos reales, compara con el prototipo validado, comprueba parcial/conflicto, mentas en los dos órdenes y el editor con historial, deshacer y Global Template en proyectos temporales. No forma parte del CI.

`--usum-bag-coexistence-real <RomFS USUM original> [<Bag.cro con otro parche>]` comprueba en memoria, con el `Bag.cro` real, que las mentas conviven con otros parches de `Bag.cro` que respetan sus anclas (en los dos órdenes) y que se rechazan los que tocan lo que necesitan; con el segundo argumento, instala las mentas sobre ese `Bag.cro`. No forma parte del CI.

`--profiles-only` verifica los perfiles compartibles de los juegos 3DS (formato 1; XY, ORAS, SM y USUM): exportación y exclusiones, ausencia de rutas locales, lectura estricta, compatibilidad y conflictos con el proyecto, selección de secciones, aplicación por la reproducción existente y por el ejecutor real de Global Template sobre un proyecto sintético, historial, deshacer y los diálogos WPF fuera de pantalla.

`--player-caps-recipe-only` verifica, con binarios sintéticos de Ultra Sol y Ultra Luna, las recetas de Global Template que llevan una instalación manual de Player Level Caps: formato grabado, lectura, guardado y recarga de la receta, validación sin escritura, reproducción en otro proyecto (solo cambian Battle.cro y code.bin), reapertura, deshacer, reemplazo de una tabla instalada y rechazo sin escritura de recetas no válidas o de proyectos incompatibles.

`--levelup-power-only` verifica en memoria, con tablas sintéticas de X/Y, Rubí Omega/Zafiro Alfa, Sol/Luna y Ultra Sol/Ultra Luna, la opción «Escalar potencia según el nivel» de Level Up Moves: desactivada reproduce exactamente el algoritmo y la secuencia aleatoria anteriores; activada ordena los ofensivos de menor a mayor potencia efectiva con los mismos movimientos, niveles, STAB y exclusiones; estado, daño fijo y potencia variable conservan su posición; potencias de un balance CSV y de una edición posterior en disco; historial, receta, perfil y reproducción con semilla de Batch; recetas anteriores sin la opción; Randomizado guiado (`CHK_ScalePower`) y formularios del motor original; equivalencia WPF/Batch (exacta en Gen7). Ver [LEVEL_UP_ESCALADO_POTENCIA.md](LEVEL_UP_ESCALADO_POTENCIA.md). Con los topes de potencia por nivel de aprendizaje (`Settings.PowerCaps`, P2.2-F) en XY, SM y USUM, comprueba: ningún ofensivo supera el tope de su nivel; niveles y número de movimientos intactos; sin repetidos ni excluidos; con orden aleatorio, solo cambian los que superaban el tope; registro e historial solo con topes; tablas inválidas rechazadas; y lectura desde una receta.

`--trainer-mega-stone-only` verifica en memoria (Sol/Luna y Ultra Sol/Ultra Luna) que un Pokémon de entrenador cuya Megapiedra provoca la elección de otra Mega conserva la piedra de la nueva especie con objetos aleatorios y Smart Items activados, y que con «Ensure Post-Game Mega Evolutions» desactivada deja de ser una Mega y no guarda una piedra ajena. En X/Y y ORAS verifica que los objetos aleatorios se sortean aunque la tabla instalada no tenga reglas, y que una tabla con reglas sigue decidiendo, y que los premios aleatorios y el ajuste de nivel apagados no se activan por su porcentaje.

`--trainer-move-power-only` verifica en memoria, con tablas sintéticas de X/Y, Rubí Omega/Zafiro Alfa, Sol/Luna y Ultra Sol/Ultra Luna, la opción Progressive Move Power de los entrenadores: tabla, CSV y validación; clasificación de multigolpe, estado, daño fijo, KO directo, reflejo y potencia variable; nivel 16 con máximo 65 sin V de Fuego ni Terremoto; movimientos aleatorios, naturales, «Forzar ataques potentes», Better Movesets y StrongStat dentro del rango; reglas contradictorias y conjuntos insuficientes con diagnóstico; balances del proyecto; nivel final de cada miembro; Metrónomo y movimientos originales sin filtrar; con la opción desactivada, resultados y secuencia aleatoria fijados contra el código anterior; historial, receta, recetas antiguas, Global Template y template de LegacyBatch; equivalencia aplicación/LegacyBatch y Gen6/Gen7, y validación final antes de Smart Items. `--trainer-move-power-reference` imprime las huellas de esos escenarios con la opción desactivada para regenerar la referencia. Ver [PROGRESSIVE_MOVE_POWER.md](PROGRESSIVE_MOVE_POWER.md).

`--history-v3-only` verifica con archivos sintéticos la extensión V3 del historial ([HISTORIAL_EXTENSION_V3.md](HISTORIAL_EXTENSION_V3.md)): contrato, codificación canónica, persistencia, historiales anteriores, reescritura por una versión anterior, extensión alterada, corrupta o incompatible, interrupciones y recuperación, deshacer/rehacer y exportación/importación. No usa ROMs.

`--profile-v2-only` verifica la infraestructura de Profile V2 ([PROFILE_V2.md](../contracts/PROFILE_V2.md)), con documentos sintéticos:

- ida y vuelta sin pérdida;
- canonicalización (orden de propiedades, sangría, escape, nulos y vector fijo) y huellas;
- manipulación del documento, las operaciones, su orden y los contenidos incorporados;
- semillas UInt64 en sus límites, `legacy-int32` negativas, `per-run` y derivación independiente de la posición;
- identidades repetidas y duplicación;
- dependencias, conflictos y ciclos;
- versiones y algoritmos desconocidos;
- límite de 4 MiB;
- cobertura frente a reproducción y declaraciones de verificación que no acreditan;
- campos desconocidos;
- datos no portables;
- tipos registrados sin ejecutor;
- lectura y escritura sin tocar un proyecto.

No usa ROMs ni proyectos y no ejecuta ningún perfil.

`--profile-v2-conversion-only` verifica los conversores de Profile V2 ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Formatos anteriores»), con documentos sintéticos:

- Global Template clásico de XY, ORAS, SM y USUM, solo con operaciones y ordenado (fases anteriores, internas y posteriores al bloque), con acciones y operaciones repetidas y la configuración de las acciones nativas;
- secuencias rotas, repetidas o ambiguas;
- Profile V1 con metadatos, requisitos, omisiones y huella alterada;
- `xy-v1` contra `Gen6MintExecutionContract.SeedForRom`, con vectores fijos;
- `legacy-int32` con semillas negativas y ausencia de semilla;
- contenidos incorporados, deduplicados, alterados o ausentes y el límite de 4 MiB;
- marcadores CRO/CRR heredados y preventivos;
- cobertura parcial;
- exportación compatible y no representable (contenidos en parámetros y `RandSettings`, subconjuntos de juegos, requisitos impuestos o no, omisiones, orden de la fase manual), y conversión de ida y vuelta;
- `Game: "ANY"` en X/Y y determinismo frente a las opciones;
- reglas del flujo heredado en el lector;
- determinismo;
- independencia de archivos externos y ausencia de escrituras.

No usa ROMs ni proyectos y no ejecuta ningún perfil.

`--profile-v2-history-only` verifica la creación de perfiles desde el historial efectivo ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Creación desde el historial»), con historiales sintéticos:

- operaciones principales, secundarias, mapas y mecánicas nativas, repetidas, deshechas y rehechas, en su orden;
- identidades repetidas en aplicaciones independientes (también de un perfil), con su semilla registrada;
- semillas `dr-seed-1` derivadas y explícitas, `legacy-int32` negativas y ausentes;
- varios Global Templates consecutivos como flujos heredados incrustados, entre operaciones modernas;
- templates compuestos completos, incompletos, con una parte deshecha o con operaciones intercaladas;
- la identidad de ejecución con flujos (semilla alterada o falsificada) y sin ellos;
- contenidos de operaciones omitidas, también con varios contenidos y uno ausente;
- limitaciones en cadena y recetas capturadas con varios tipos de operaciones manuales (PV1-STRIP-ORDER), y orden preservado con su evidencia (`ManualEdits.Order`) en Strip, Profile V1, capturas y conversión;
- templates incorporados, MT y tutores con varios sorteos y marcadores CRO/CRR;
- dependencias de orden por flujo de datos, precondiciones y huellas de entrada;
- operaciones locales, restauraciones, entradas sin extensión, alteradas, extensiones corruptas o incompatibles, contenidos ausentes y rutas locales;
- el contrato de los flujos incrustados y de las huellas de entrada;
- determinismo, independencia de los perfiles creados y el límite de 4 MiB;
- un proyecto en disco leído sin escribir nada y un guardado interrumpido rechazado.

No usa ROMs y no ejecuta ningún perfil.

`--profile-runner-only` verifica el runner de Profile V2 ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Ejecución») sobre proyectos sintéticos de Ultra Sol/Ultra Luna y X/Y:

- registro de ejecutores: los tipos con ejecutor coinciden con los de producción; los ejecutores sintéticos solo existen en la suite;
- planificación sin escrituras: integridad, destino, selecciones parciales, dependencias y conflictos, tipos sin ejecutor, configuración, contenidos incorporados alterados o ausentes, requisitos, precondiciones estáticas y diferidas, huellas de entrada como evidencia y semilla `fixed`;
- ejecución moderna sintética: tipos repetidos en orden, mismo resultado con la misma semilla, semillas por identidad independientes de otras operaciones, semillas explícitas (también negativas) y restauración del generador y de los estados estáticos;
- transacción e Historial V3: fallo antes y durante la ejecución, cancelación, precondición dinámica, escritura fuera del staging, plan obsoleto, confirmación interrumpida con recuperación, una entrada por unidad sin capturas duplicadas, extensión con aplicación y perfil, perfil creado después desde el historial, deshacer simple y deshacer/rehacer de la aplicación;
- bloques heredados contra el motor original (Global Template en vista previa con la misma semilla): receta clásica con fase manual base, solo manual, ordenada, `rng.seed` de X/Y, semilla negativa, flujo cuya receta discrepa de su semilla, cancelación del motor, dos flujos independientes y un perfil mixto reproducido en una copia limpia;
- honestidad: limitaciones conservadas, potencial que no sube, selección parcial como cobertura parcial y nada verificado;
- revisión del coordinador:
  - requisitos heredados no impuestos por el motor (incumplido o desconocido) frente al instalador de Player Level Caps, que sí lo impone;
  - dependencias incorporadas, externas idénticas, distintas, ausentes y cambiadas tras planificar, con el Global Template sin cambios;
  - planificación con un guardado interrumpido; precondición `record` revalidada; planes alterados, de otro proyecto o de otro destino; perfil limitado a un juego de la familia;
  - cambios concurrentes después de la verificación y justo antes de la transacción, también al deshacer;
  - comprobación previa del motor sobre el staging, en los dos sentidos;
  - limitaciones y requisitos declarados que sobreviven al historial: requisitos y dependencias obligatorias como condiciones (un requisito incumplido bloquea la segunda aplicación), separados de las omisiones;
  - punto de restauración no guardado y poda por grupo completo;
  - precisiones finales: operación sustituida con el mismo identificador (también con la huella recalculada), precondición estática rota antes de la instantánea, archivo A → B → A modificado antes de confirmar o de deshacer, y bytes anteriores de la primera unidad heredada.

No usa ROMs ni valida el juego.

`--profile-executors-only` verifica los ejecutores de los randomizadores principales ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Ejecutores principales») en XY, ORAS, SM y USUM sintéticos. Referencia: el editor aplica cada operación en un proyecto, se crea el perfil desde su historial y el runner lo aplica en otro idéntico; los bytes deben coincidir. Comprueba además configuración desconocida o ausente, también anidada (controles, reglas de entrenadores, rangos BST y templates), la equivalencia entre lo declarado y lo ejecutado, la compatibilidad repetida sobre el staging, compatibilidad por generación, contenidos incorporados, historial y perfil reconstruido, semillas derivadas, explícitas y heredadas negativas, aislamiento, operaciones repetidas, selección parcial, dependencias, fallo intermedio sin cambios, deshacer, rehacer, nuevas identidades al reaplicar y perfiles mixtos con un bloque heredado. Tarda varios minutos. No usa ROMs ni valida el juego.

`--profile-editors-only` verifica los ejecutores de los editores secundarios ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Editores secundarios») con las fixtures sintéticas de sus editores, sin ROM ni juego. Por cada tipo y familia admitida: el editor aplica la operación, se crea el perfil desde el historial y el runner lo aplica en un proyecto idéntico (mismos bytes), el perfil reconstruido desde ese historial se vuelve a aplicar en un tercero, y una opción desconocida o ausente bloquea. Comprueba además los modos CRO/CRR (heredado, ausente, preventivo, contradictorio y con `static.crr` obsoleto), las mentas sin parche, la compra única y los borradores no reproducibles, las semillas de los pasos y de los sorteos, las precondiciones de registros, la sincronización de descripciones, dos operaciones de tiendas en un perfil, la identidad de `code.bin` (proyectos con solo `.code.bin`, en las tres combinaciones de nombres, con deshacer, rehacer y precondiciones `file` y `record`), las precondiciones efectivas de las ediciones a mano y la cobertura parcial, el potencial de las descripciones de MT Gen6 y Gen7, y un perfil mixto con bloque heredado, C3 y C4 (deshacer, rehacer, dependencias y fallo sin cambios). Tarda unos 6–9 minutos. Cada proceso del runner trabaja en su propia carpeta temporal (`TMP`/`TEMP` = `%TEMP%\DR-Tests\p<pid>`, que se elimina al salir si queda vacía). Así, las comprobaciones que cuentan las carpetas `DR-profile-run-*` (`Tx_CancellationWritesNothing`, `Legacy_StagesRemoved`) no ven las de otra suite que corra a la vez.

`--profile-manual-only` verifica los ejecutores de las ediciones manuales ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Ediciones manuales») con fixtures sintéticas, sin ROM ni juego. Por cada variante de `record.edit` y familia (Pokémon, movimientos, ranuras y campos de los editores de registros, aprendizajes con repeticiones y orden, tabla de tipos, MT y tutores Gen7, Pickup y tiendas a mano) y por cada editor de `records.without-megas`: el editor guarda en un proyecto, el perfil de ese historial se aplica en otro idéntico (mismos bytes, una sola entrada en el historial, sin semilla) y el perfil reconstruido se aplica en un tercero; una opción desconocida o ausente bloquea. En las relativas comprueba que sin sus precondiciones, con la clasificación cambiada a absoluta o con una precondición incorrecta no se escribe nada. Comprueba además que las randomizaciones con alcance explícito solo escriben su alcance (base de `AfterRandom` por registro), una aleatorización seguida de una edición (mismos bytes, relación por `OperationId` y reconstrucción), registros independientes sin dependencia ficticia, otra semilla anterior (la edición conserva los valores nuevos; una relativa sobre otro resultado se rechaza), ediciones consecutivas del mismo registro, campos, registros, editores y tipos inexistentes o bloqueados, familias incompatibles, modos CRO heredado y preventivo, `code.bin` y `.code.bin`, compatibilidades por bits y un perfil mixto con bloque heredado, C3, C4 y D1 (deshacer, rehacer y fallo sin cambios). Tampoco se debe lanzar a la vez que otra suite del runner de Profile V2.

Las suites largas de perfiles admiten una parte como argumento. Las partes no dependen entre sí y pueden ejecutarse a la vez en copias distintas del runner; sin argumento se recorren todas.

| Suite | Partes |
|---|---|
| `--profile-executors-only` | `XY`, `ORAS`, `SM`, `USUM`, `shared`, `review`, `mixed`, `reminder` |
| `--profile-editors-only` | `XY`, `ORAS`, `SM`, `USUM` (con `:0` o `:1`, media familia), `shared`, `preconditions`, `cro`, `rules`, `mixed` |
| `--profile-manual-only` | `XY`, `ORAS`, `SM`, `USUM`, `shared`, `rules`, `owned` |
| `--profile-templates-only` | `XY`, `ORAS`, `SM`, `USUM` (con `:0` a `:3`), `Contents`, `Rules`, `Sequence`, `Seeds`, `Strict`, `Blocks`, `Native`, `Families`, `Mixed`, `Owned`, `BuiltIn`, `Integrated` |
| `--profile-maps-only` y `--profile-native-integrity-only` | `XY`, `ORAS`, `SM`, `USUM`, `rules` |
| `--profile-runner-only` | `planning`, `modern`, `transactions`, `legacy`, `review` |
| `--profile-batch-only` | `batches`, `legacy`, `failures`, `ui` |
| `--history-capture-only` | `USUM`, `XY`, `editors`, `maps`, `systems`, `closing` |

`--profile-economy-only` ejecuta solo las comprobaciones de «Aplicar economía» y del multiplicador de precios en perfiles, con las entradas anteriores a su registro (sintético, sin ROM ni juego).

`--king-shield-only` ejecuta solo las comprobaciones del efecto de Escudo Real en Gen6: el template, la tarjeta del editor de movimientos y las firmas de `DllBattle.cro` (sintético, sin ROM ni juego).

`--profile-manual-review-only` ejecuta solo las comprobaciones de la revisión de P1.4-D1 (pocos minutos): una precondición declarada por el perfil se registra en `Mandatory`, el perfil reconstruido la conserva y bloquea donde no se cumple, mientras una huella ordinaria sigue siendo evidencia; y un guardado interrumpido que aparece al replanificar, tras crear el staging, tras una unidad, tras la verificación final o justo antes de la transacción se rechaza sin recuperarse; el proyecto, el diario, la extensión y el guardado pendiente quedan intactos (con y sin historial previo; sin él, el rechazo justo antes de la transacción conserva el diario y la extensión vacíos que había creado el commit). Además, un diario y una extensión modificados por otro proceso y listados en el manifiesto de un guardado pendiente se conservan byte a byte al rechazar. Están incluidas en `--profile-manual-only`, que es la que ejecuta el CI.

`--profile-templates-only` verifica los ejecutores de los templates ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Templates») con fixtures sintéticas, sin ROM ni juego. Por cada variante y familia admitida: el editor aplica el template en un proyecto (CSV de evoluciones, CSV de balance de movimientos con y sin alcance parcial, balance incluido en la aplicación y los cinco tipos del estudio con sus modalidades de tiendas), el perfil de ese historial se aplica en otro proyecto idéntico con el CSV ya borrado (mismos bytes, una sola entrada en el historial, sin bloque ni asset persistente), el perfil reconstruido se aplica en un tercero, y una opción desconocida o ausente bloquea. Comprueba además el contenido incorporado (CSV cambiado o borrado después, contenido alterado o ausente, huella que no es la suya, `LegacyDefault` sin contenido), las reglas interpretadas de otro modo y la huella de reglas ausente, aplicaciones repetidas, en orden, sin cambios y en otro orden, la semilla del estudio (la registrada, una sustituida en la operación y la configuración, y una contradictoria), el contenido estricto del template (campos, tipos, generación, juego, filas, valores y catálogos), los bloques (varias partes, condiciones sobre el primer estado, sin cierre, con una parte deshecha o intercalados), las mecánicas de combate nativas bloqueadas, las familias, un perfil mixto con C3, D1 y D2 y su deshacer, y que la ejecución no deja carpetas privadas ni diarios, assets ni puntos de restauración duplicados.

`--profile-templates-review-only` ejecuta solo la revisión del coordinador de D2, sin repetir la matriz completa: los bloques reales del estudio, las reglas internas del balance contra el editor (con el CSV instalado sustituido por uno sin filas, por otro con filas y por ninguno, y reglas o huellas ajenas rechazadas) y la aplicación mixta con C2, C3, C4, D1 y D2 (mismos archivos, registro único, deshacer, rehacer y un fallo dentro de un ejecutor D2 tras unidades anteriores en el staging). Las condiciones de los bloques compuestos se prueban en `--profile-v2-history-only` (`BlockPre_*`).

`--profile-maps-only` verifica los ejecutores de mapas ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Mapas») con mapas sintéticos escritos como archivos del proyecto, sin ROM ni juego. Por cada variante (enfermera, mover y orientar NPC de X/Y; visión de entrenador de ORAS; zonas de captura de X/Y y ORAS con tablas compartidas y con hierba generada; enfermera, mover NPC, orientar entrenador, zona de captura e hierba visible de USUM): el servicio del editor aplica la edición en un proyecto, el perfil de ese historial se aplica en otro idéntico (mismos bytes, una sola entrada, la misma instrucción, resultado y condiciones, sin respaldos del editor ni subida del potencial) y el perfil reconstruido en un tercero; un campo o parámetro desconocido o ausente, una instrucción inventada, un derivado distinto, un `ResultKey` ajeno, una precondición falsa o quitada bloquean. Comprueba además las semillas de la hierba de X/Y (`legacy-int32` negativa, sustituida con `GrassSeed` y regenerando `GrassSlots`, contradictoria, ausente, sorteo no declarado, semilla en una variante determinista), los bloqueos (zona experimental, recordador sin perfil acreditado y fuera de X/Y, otro juego, celdas, NPC inexistente), la identidad de los eventos USUM, secuencias sobre la misma zona, la simplificación de restauraciones y su omisión sin prueba, y un perfil mixto con bloque heredado, C3, C4, D1, D2 y D3 (fallo tras unidades anteriores, deshacer y rehacer).

`--profile-maps-review-only` ejecuta solo la revisión del coordinador de D3. Comprende:
- Variantes de X/Y y USUM con miembros realmente comprimidos (LZ11), con la misma comprobación editor ↔ perfil, y una lista de modelos Gen6 cruda que empieza por 0x11.
- Que el lector genérico rechazaría esas condiciones, y la representación única por archivo.
- Las dependencias de lectura de una propuesta (`VerifiedReads`).
- La simplificación de restauraciones con evidencia incompleta (`RestoreReview_*`: entrada intermedia sin descripción, que lee o escribe el mapa con otra grafía, consumidores posteriores de la edición o de la restauración, entradas intermedias con cobertura `partial` o `none`, y restauraciones posteriores que nombran una instancia de la pareja). `--profile-restore-review-only` ejecuta solo estas últimas (`RestoreReview_*`).

`--profile-native-integrity-only` verifica los ejecutores de las mecánicas nativas independientes ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Mecánicas nativas»): integridad CRO/CRR con y sin static.crr (XY, USUM), aceptar cualquier Pokémon (XY, ORAS), O-Poderes (XY, ORAS), Shiny Rate al aplicar (XY, USUM) y restaurar, obediencia (SM, USUM) y pista del Ultraviaje (USUM). Por variante: el instalador guarda en A, el perfil de ese historial escribe los mismos bytes en B y el reconstruido otra vez en C; instrucción, estado, capacidad, juego, parámetros y opciones estrictos; precondiciones de bytes eliminadas o alteradas y reaplicación sobre el estado instalado bloqueadas; otro inventario CRO, CRO con otro contenido (sin reproducción exacta acreditada), idempotencia y CRR conservado con `UpdateCRR=false`; sin reparación implícita ni cambio del modo CRO; `code.bin`/`.code.bin`; ofertas conservadas y selector ORAS desconocido; aplicar y restaurar Shiny en un perfil y tasas que la tabla no da exactamente; campos de O-Poderes no nombrados; variantes bloqueadas (USUM de intercambios, texto sin su archivo); perfil mixto C2–D1 + D4-A con fallo tras unidades previas, deshacer y rehacer. Fixtures sintéticas (CRO, `code.bin` y texto construidos por las pruebas), sin ROM ni juego.

`--profile-native-review-only` ejecuta solo la revisión del coordinador de D4-A. R01: cada variante habilitada sin cambios (reparación CRO, CRO/CRR, aceptar cualquier Pokémon en XY y ORAS, O-Poderes, aplicar y restaurar Shiny, obediencia, pista del Ultraviaje) registra lo que leyó con su huella, sin escribir ni añadir condiciones; una reparación con cambios conserva el CRO que solo leyó; una operación anterior cambia `code.bin`, la posterior lo lee para confirmar su estado, el perfil reconstruido conserva el orden y las condiciones originales siguen siendo obligatorias. R02: Shiny Rate al aplicar y restaurar con y sin `DEFINITIVE_BATCH_REPLAY=1` (mismos bytes, misma captura de `Settings`, entorno intacto) y el replay heredado sin cambios. Sintética, sin ROM ni juego.

`--profile-native-gameplay-only` verifica los ejecutores de los parches nativos de jugabilidad ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Parches nativos de jugabilidad»): zonas de captura globales (XY, ORAS; identidad del manifiesto por `ManifestSHA256`, manifiesto ausente, distinto o con eliminaciones, proyecto parcial con y sin condiciones), recordador USUM con un motor sintético (alias `code.bin`/`.code.bin`, motor ausente, error, sin informe, archivo sin generar, escritura en el staging, estado instalado bloqueado, cancelación entre unidades y durante el motor, temporales eliminados), Mega desde el inicio (`static.crr` intacto), clases X/Y (`Count` derivado, solo el byte de clase, entrenadores aleatorizados antes y restaurados después), Caramelos Raros (Rubí Omega bloqueado, Zafiro Alfa y X/Y rechazados), Disfraz (claves de reparación rechazadas) y Multitipo (US y UM, perfil de otro título). Cada tipo: configuración estricta, A→B→C, precondiciones, reaplicación, sin cambios con lecturas reconstruidas, archivos compartidos (`Battle.cro` con la integridad CRO, `code.bin` con Shiny Rate) y un perfil mixto XY con fallo tardío, deshacer y rehacer. El manifiesto, los perfiles de Multitipo y el motor son sustitutos sintéticos por un seam interno; ninguno aparenta un recurso original. Sintética, sin ROM ni juego.

`--profile-native-addons-only` verifica los ejecutores de los complementos nativos ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Complementos nativos»): Player Level Caps, mentas e iconos, Persistent Items, Sistema Alfa y Mega Ability Sync de USUM con la cadena instalador → perfil → historial → perfil reconstruido; tabla registrada e independencia de `DEFINITIVE_BATCH_REPLAY`; modos CRO `legacy` y `preventive` sin reparación; imágenes locales de iconos ausentes o alteradas; mentas e iconos en un perfil; rechazos de las variantes X/Y experimentales o solo acreditadas; configuración estricta, precondiciones, estados ya instalados; composición sobre un `Battle.cro` compartido con deshacer, rehacer, fallo tardío y conflicto. Incluye las comprobaciones de registro de C3, C4, D1, D2, D4-A y D4-B, y las de la revisión: R01 (las lecturas indirectas de los iconos, como ExHeader y el inventario CRO, se registran como dependencias y se conservan en orden en el perfil reconstruido) y R02 (marcadores CRO ausentes, modo explícito, conflictos y comparación estricta del resto de ejecutores). Fixtures y catálogos sintéticos, sin ROM ni juego.

`--profile-native-transversal-only` verifica la integración transversal de P1.4-D4-D ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Integración transversal»): `trades.accept-any` en Ultra Sol y Ultra Luna, `BattlePatch` con código en `template.csv` y en el estudio (XY, ORAS), tiendas Gen7 del estudio con el modo CRO/CRR registrado (preventivo y heredado; sin modo, bloqueadas; el mismo modo en el plan y en la ejecución, sea cual sea el ambiental; las lecturas del inventario CRO conservadas del editor al perfil reconstruido), compra única y lista blanca (escrituras declaradas, contrato y negativas), la reparación registrada del Disfraz (solo `static.crr`, solo los hashes del CRO o ambos, y registros contradictorios), la negativa general de reparaciones, el recordador X/Y con reparación y la Mega preventiva bloqueados, y una composición con fallo tardío, deshacer y rehacer. Proyectos sintéticos; no usa ROMs ni valida el juego.

`--profile-manager-only` verifica el gestor de perfiles ([GESTOR_PERFILES.md](GESTOR_PERFILES.md)) con proyectos sintéticos, ejecutores sintéticos y el ejecutor heredado de producción, y la vista WPF fuera de pantalla: biblioteca (lista, archivo ilegible intacto, retirada a `eliminados`), importación de Profile V2, Profile V1, Global Template y receta `ANY` sin tocar el origen, ediciones (datos, título, política de semilla, nuevas semillas, retirada con omisión declarada), selección por dependencias y flujos, plan sin escritura, aplicación por el runner con registro en Historial V3, deshacer y rehacer la aplicación, cancelación sin cambios, controles y acciones bloqueados durante la aplicación salvo Cancelar y recuperados tras éxito, fallo o cancelación, salida bloqueada, perfil de otro juego, creación desde el historial, exportación portable, ruta de navegación y ausencia de recortes. Desde P2.2-D, también la sección «Oficiales»: recursos incrustados idénticos a `profiles/official/` y con las huellas del manifiesto, selección de los ocho Title ID, solo lectura, «Duplicar para editar», catálogo de otra versión, aviso de familia reducida, complementos con conflictos y variantes, y ejecución por el runner con semilla nueva registrada en el historial (catálogo sintético). Desde P2.2-J, también los avisos de familia, la guía con el catálogo y los complementos elegidos, la guía retirada al deshacer y regenerada al rehacer, y el Batch con un perfil oficial (lista, solo lectura, complementos y conflicto, semilla nueva por lote y guía de cada ROM con catálogo y complementos). Guarda capturas en `profile-manager/` junto al runner. Sin ROM ni juego.

`--profile-batch-only` verifica el Batch desde un perfil ([BATCH_PERFILES.md](BATCH_PERFILES.md)) con proyectos sintéticos, ejecutores sintéticos, el ejecutor heredado de producción y una reconstrucción sustituta: plan sin escritura, semillas `dr-seed-1` por ROM, semilla fija, nueva e indicada, varias ROMs con contenidos distintos, origen e historial intactos, progreso, informe sin rutas locales, repetición desde el informe (completa y de una ROM sola), equivalencia con `ProfileRunner` individual (ROM 1 y ROM 3), semillas registradas sin cambios y «Nuevas semillas, mismas reglas» determinista sin tocar el perfil guardado, receta convertida por el motor heredado, selección parcial y dependencias, fallo de una ROM, reconstrucción inválida, cancelación (durante el lote y antes de empezar), copias aisladas con su historial, rechazo de un origen cambiado, conservación de la copia de un motor sin cierre confirmado frente a la limpieza del lote, entradas comunes (historial, contenido, guardado interrumpido y cabecera NCCH de ORAS que cambian entre dos ROMs), ROM publicada con fallo del proyecto conservado, informe que aparece tras planificar o que se reemplaza durante el lote, la vista WPF (pestaña clásica, plan, planificación única y obsoleta descartada, bloqueo durante la ejecución salvo Cancelar, pestaña del lote al frente, sin otra generación, salida bloqueada, resultados, repetición con comparación de contenido) y la ruta de navegación. Guarda capturas en `profile-batch/` junto al runner. Sin ROM ni juego.

`--profile-regenerate-characterization-only` verifica la corrección P2.2-H01 (opción B) del hallazgo H-01 de P2.2-A: «Nuevas semillas, mismas reglas» sobre los borradores de MT Gen7 y de tutores USUM, las tiendas Gen7 (pasos heredados y flujos `dr-seed-1`) y las plantillas del estudio (XY y USUM). Por cada caso crea el perfil desde el historial del editor, comprueba que `RegenerationScope` las cuenta como conservadas, aplica `ProfileEditing.Regenerate` y planifica con `ProfileRunner` y con `ProfileBatch` en los dos modos de semillas. Esas operaciones conservan su semilla registrada (siguen `explicit`), el perfil regenerado se planifica, el lote con «Nuevas semillas» se planifica y todas las ROMs repiten la misma semilla (`VariesPerRom=false`), y el aviso del lote ya no recomienda «Nuevas semillas» porque no puede variarlas. La MT Gen6 es el control: sigue pasando a `derived` y varía por ROM. Incluye además la comprobación D-10: el motor de entrenadores (XY y USUM), sin aleatorizar especies, con los movimientos originales y «Movimientos mejorados» en todas las categorías, cambia los movimientos y conserva especie, forma y nivel. Solo planifica: no escribe en el proyecto. Proyectos sintéticos, sin ROM ni juego.

`--rom-analysis-only` verifica el análisis de una ROM ([ANALISIS_ROM.md](ANALISIS_ROM.md)) con proyectos sintéticos de X/Y, ORAS y USUM cuya «ROM» se cambia byte a byte: comparación exacta y de solo lectura, archivos no incluidos, cancelación, base sin reconocer o modificada, deducción, perfiles, ejecución, rechazo sobre una tabla ya modificada, configuraciones alteradas, historial, panel y Megaevoluciones de tres ranuras. `--rom-analysis-real` hace lo mismo con una ROM real (ver la tabla).

`--official-catalog-only` verifica el catálogo de perfiles oficiales ([OFFICIAL_CATALOG.md](../contracts/OFFICIAL_CATALOG.md)) con un manifiesto y documentos sintéticos de las cuatro familias: lectura estricta de cada documento, SHA-256, límite de 4 MiB, versión de la aplicación, semilla `per-run` e identidades deterministas (autoría repetida con los mismos bytes). Selección por título: Ultra Sol y Ultra Luna, X/Y con y sin Player Level Caps o Persistent Items, Rubí Omega con caramelos y Zafiro Alfa sin ellos, y Sol/Luna con un documento; además, cabecera ausente, Title ID desconocido o de otra familia. Para cada familia y título, la selección por defecto y cada complemento se planifican con `ProfileRunner`, y todas las combinaciones compatibles toman una sola variante por ranura. También rechaza, con su código, huellas y versiones distintas, documentos ausentes o alterados, conflictos o variantes no excluyentes, familias reducidas sin piezas ausentes, la política de títulos de D-03, complementos incompatibles y combinaciones sin variante precompuesta. Carga desde carpeta sin escribir. Desde P2.2-C, también:
- valida el catálogo real de `profiles/official/` (OF-03): lectura estricta, identidades deterministas, semillas por ejecución, tamaño, ausencia de datos del juego y selección por Title ID de los ocho títulos;
- comprueba con proyectos sintéticos Pickup sin `Rates` (se conserva la tabla del proyecto; con `Rates`, los mismos bytes que antes);
- comprueba las mentas aplazadas tras `patch.nature-mints` en el mismo plan, en Pickup, objetos de campo y tiendas (P2.2-D);
- desde P2.2-J, el formato 2 del manifiesto (avisos de familia, rechazo de la versión 1 y de avisos vacíos, repetidos o largos) y, en el catálogo real, los complementos de cada perfil, sus operaciones y las variantes (OF-06 y los tutores de OF-02 en USUM), el aviso H-01 en el manifiesto y que ninguna combinación permitida rompa una precondición registrada (solapes de bytes entre complementos y operaciones posteriores).

Sin ROM ni juego.

`--level-guide-only` verifica la guía de niveles ([GUIA_NIVELES.md](GUIA_NIVELES.md)) de las cuatro familias: orden de los hitos, importantes y jefes bajo su ventana de la cronología, marca «≈» de los situados por nivel, entrenadores sin lugar, tótems y Ultra Necrozma aparte, partes ausentes, cabecera y Player Level Caps instalado o ausente. Con proyectos sintéticos de X/Y, Rubí Omega/Zafiro Alfa, Sol/Luna y Ultra Sol/Ultra Luna comprueba que no aparecen especies, movimientos ni objetos, que solo se escribe la guía (bytes e historial intactos), que queda fuera de RomFS/ExeFS, que sus niveles coinciden con las tablas decodificadas de los GARC y que un fallo se devuelve sin excepción. Sin ROM ni juego.

`--official-catalog-author`, `--official-catalog-evidence` y `--official-catalog-relearner` son herramientas de autoría con extracciones reales, fuera del CI ([OFFICIAL_CATALOG.md](../contracts/OFFICIAL_CATALOG.md)). `--official-catalog-manager` (P2.2-D) abre en el gestor una copia de X, Rubí Omega, Sol y Ultra Luna por cada perfil del catálogo (desde P2.2-I, los ocho de `2026.12-of05`, uno tras otro), comprueba que «Oficiales» lista el perfil con el documento del título, lo planifica y lo aplica desde el gestor (desde P2.2-J, también con cada complemento por separado y con todos a la vez si son compatibles, cada combinación en su copia; deshace y rehace la aplicación por defecto si tiene todos sus puntos de restauración; una selección que deja operaciones del documento fuera da cobertura parcial), comprueba la semilla en el historial y lo duplica en una biblioteca de la carpeta de trabajo. Desde P2.2-G también comprueba la guía de niveles junto al proyecto: cabecera con el perfil, el catálogo, los complementos y la semilla, retirada al deshacer y regenerada al rehacer, fuera de RomFS/ExeFS y cada nivel igual al de las tablas decodificadas de los GARC guardados; con `DR_LEVEL_GUIDE_EVIDENCE` copia las guías a esa carpeta (`<título>_<perfil>_level-caps.txt`). Desde P2.4, antes de borrar cada copia, analiza los archivos (D-08): cada CRO cambiado conserva sus hashes y `static.crr` acredita todas las CRO; con la tabla inversa (OF-09, OF-10 o el complemento `inverse`), la tabla de la copia es la inversa de la original en la misma posición y la operación solo escribe `DllBattle.cro` y `static.crr` (Gen6) o `code.bin` (Gen7). `--official-catalog-author` genera los perfiles de la versión (desde P2.2-K, OF-04 y OF-05; en P2.4, los diez) y copia los demás del catálogo del repositorio; admite `DR_OFFICIAL_AUTHOR_ONLY` y `DR_OFFICIAL_AUTHOR_REUSE`; `--official-catalog-manager` admite `DR_OFFICIAL_MANAGER_ONLY` (claves separadas por comas) para repetir la pasada solo con algunos perfiles y `DR_OFFICIAL_MANAGER_TITLES` (`X`, `OR`, `S`, `UM` separados por comas) para repartirla por títulos entre varios procesos con carpetas de trabajo distintas; desde P2.4, `DR_OFFICIAL_MANAGER_ALL=1` aplica solo la selección con todos los complementos (o la de por defecto si no tiene), para una pasada corta ([OFFICIAL_CATALOG.md](../contracts/OFFICIAL_CATALOG.md)). Borra cada copia al terminar.

`--profile-accreditation-only` verifica los contratos de portabilidad de P1.4-E ([PROFILE_V2.md](../contracts/PROFILE_V2.md)): las propiedades de cada rango del template Wild (`WildRangeV1`) siguen a la fila por identidad acreditada (editar, reordenar, añadir) y se declaran cuando no la hay (eliminar, dividir, combinar, cambiar niveles, eliminar y añadir), y el ciclo Editor → V3 → V2 → runner → V3 → V2 en Ultra Sol/Ultra Luna conserva el template o la limitación. Las tablas instaladas de entrenadores se leen en una sola instantánea (reglas y huella de los mismos bytes) y se registran como evidencia `external:` en X/Y (ninguna en Ultra Sol/Ultra Luna). El runner real las compara sin bloquear: misma tabla, tabla modificada (también entre la replanificación y la lectura), tabla no instalada, tabla registrada no leída, tabla leída no registrada, lectura no acreditable y perfil anterior. Comprueba `InputsMatch` del plan y del informe efectivo, avisos, potencial y perfil reconstruido. Un Global Template o Profile V1 sin marca de orden y con varios tipos manuales declara `orden-manual` al convertirse directamente, conservando el orden almacenado. Sintético; sin ROM ni juego.

`--profile-gameplay-review-only` ejecuta solo la revisión del coordinador de D4-B (ya incluida en `--profile-native-gameplay-only`, por eso no tiene entrada propia en el CI). R01: las comprobaciones de registro de C3, C4, D1, D2 y D4-A ya no esperan sin ejecutor ningún tipo habilitado por D4-B; D4-C, `template.stats` y los tipos locales siguen sin él. R02: el motor legítimo deja intacto su proyecto de entrada; un motor que cambia bytes del staging conservando tamaño y fecha, que añade o elimina un archivo o que escribe directamente se rechaza sin cambios ni historial. R03: un motor que confirma su inicio, inicia un proceso hijo y espera se cancela mientras corre; el motor, su proceso y el hijo ya no existen al volver, un proceso sintético ajeno sigue vivo, los temporales se eliminan y el proyecto y su historial quedan intactos. Con una seam que simula que Windows rechaza terminar el grupo, la cancelación falla de forma explícita (`execution-failed`), conserva los temporales mientras el motor sigue vivo y no escribe nada (la prueba detiene después su propio motor con un archivo de parada); también se conserva y se nombra el staging de la aplicación que recibió el motor; un grupo cuyos procesos ya terminaron no es un fallo; con un token vivo sin cancelar el perfil se aplica igual. Un motor que termina dejando un hijo activo hace esperar a la ejecución hasta que el hijo acaba, y cancelar durante esa espera termina al hijo; un fallo simulado de asignación o de reanudación impide que el motor llegue a ejecutarse, sin temporales, cambios ni historial. R04: el `gametext` de los nombres de clase queda como lectura, sin condición ni texto en el perfil. Sintética, sin ROM ni juego.

`--history-capture-only` verifica con tablas sintéticas de Ultra Sol/Ultra Luna y X/Y lo que registran en la extensión V3 los batch de Pokémon y movimientos, Metrónomo, evoluciones, movimientos huevo, Level Up, entrenadores y los editores secundarios (MT/MO, tutores, tiendas, intercambios, estáticos, salvajes, objetos de campo y Pickup en X/Y, ORAS, SM y USUM según disponibilidad), las ediciones de mapas sobre mapas sintéticos, las ediciones manuales, solas o intercaladas con presets, las mecánicas nativas, los templates, las aplicaciones de Global Template (también dos recetas por el motor original sobre un proyecto sintético), las operaciones locales, el inventario de puntos de escritura sobre el código fuente y los avisos: configuración aplicada, semilla usada, identidades, dependencias, templates incorporados, cancelación, fallo, ejecución sin cambios, deshacer/rehacer y que los replays no se capturan. Incluye una comprobación fuera de pantalla del editor de Level Up. No usa ROMs ni valida el juego.

`--seed-only` verifica el sistema de semillas ([SEMILLAS_DR_SEED_1.md](SEMILLAS_DR_SEED_1.md)): vectores fijos de `dr-seed-1` (semillas 0 y máxima, ROM, operación, flujos, reducción a 32 bits), serialización canónica, semillas heredadas negativas, independencia del orden, inserción y eliminación de operaciones, contextos derivados y explícitos, registros alterados, aislamiento de `Util.Rand` y de los estados estáticos registrados (restauración, ámbitos anidados, excepciones, fallos al preparar o restaurar estados, concurrencia, liberación del acceso exclusivo, bloques heredados), un motor existente dentro de un ámbito y el almacenamiento en Historial V3. Sintética: no usa ROMs ni valida el juego.

`--seed-integration-only` (CI, sintética, fuera de pantalla) verifica las semillas `dr-seed-1` en Pokémon (Personal), movimientos, evoluciones (motor original y personalizadas), movimientos huevo, Level Up, entrenadores y encuentros salvajes de X/Y, ORAS, SM y USUM, y en los editores secundarios: estáticos, Tótem BST, intercambios, MT/MO, tutores, tiendas, Pickup, objetos de campo y hierba de zonas de captura. Incluye los borradores de MT y tutores Gen7 con varios sorteos y ediciones manuales intermedias (reproducción de los bytes finales desde el registro), la aplicación de una randomización válida sin diferencias en la vista de tiendas Gen6 y los pasos de la receta de tiendas Gen7 sin sorteos.
  - Semilla de 32 bits derivada y resultado idéntico con la misma semilla, configuración, identidad y entradas, aunque el generador y `FirstMoveSequence` exteriores cambien; ambos vuelven intactos.
  - Otra sesión da el mismo resultado; otra identidad deriva su propia semilla; reordenar dos operaciones independientes no cambia sus semillas ni sus resultados.
  - Historial V3: semilla efectiva con maestra, clave igual a la identidad de la operación y sin flujos; deshacer y reproducir la semilla registrada (modo explícito) da los mismos bytes.
  - Vista previa sin escritura, operación sin cambios registrada, error dentro del ámbito, aplicación interrumpida y propuesta caducada sin cambios parciales.
  - Rutas heredadas: semillas `legacy-int32` (también negativas) en los puntos de entrada explícitos y reproducciones que conservan su flujo compartido; la herramienta «Randomizar movimientos» del editor crea la operación.
  - Concurrencia: una ruta heredada espera al ámbito abierto en otro hilo y conserva su semilla y su secuencia; una operación y una ruta heredada en paralelo dan sus resultados secuenciales; el motor de entrenadores rechaza a un llamante que retiene el generador en lugar de bloquearse.
  - Entrenadores: saneado Gen7 de movimientos prohibidos por el camino real de `FirstMoveSequence` (SM y USUM), con el estado exterior alterado; una ejecución con otras opciones en medio no deja estado estático; la captura de opciones y los formularios no sortean fuera del ámbito.
  - Interfaz: «Randomizar Pokémon» de la ventana principal y los botones de Level Up crean `dr-seed-1`, muestran o conservan la semilla de la vista previa y aplican sin volver a sortear.
  - Editores secundarios: en cada editor y juego con fixture, el mismo contrato (semilla derivada, mismo resultado con la misma identidad, estado exterior intacto, registro y reproducción explícita). Además:
    - las rutas heredadas que eligen especies no usan `Util.Rand` (sustituido por un generador que falla);
    - los flujos de la receta de tiendas Gen7: semillas por paso, solo los flujos usados e independencia al desactivar un paso;
    - semillas `int` heredadas (negativas incluidas) y opciones sin sorteo sin semilla;
    - una operación secundaria espera a la principal que retiene el generador, mientras una ruta heredada corre en paralelo sin alterarla;
    - error dentro del ámbito y propuesta caducada sin escritura;
    - rutas reales: vistas de tiendas Gen6 y Gen7, «Randomizar» de Pickup, Tótem y zona de captura.

`--input-equivalence-only` (CI, sintética, fuera de pantalla) verifica la equivalencia de entradas de P1.3-D ([SEMILLAS_DR_SEED_1.md](SEMILLAS_DR_SEED_1.md#equivalencia-de-entradas-p13-d)) en X/Y, ORAS, SM y USUM, con los servicios reales. Compara bytes:
  - Núcleo: cada tabla de sesión se lee igual que su archivo; un cambio solo en memoria se detecta y la lectura no modifica el registro; `LoadTable` recarga solo esa tabla.
  - Sesión abierta con tablas desactualizadas frente a sesión nueva: misma operación y semilla, mismos bytes. Cubre Personal seguido de encuentros y evoluciones; movimientos seguidos de Level Up (con orden por potencia) y movimientos huevo; y en X/Y y USUM, entrenadores con Progressive Move Power tras cambiar las cuatro tablas. Sin cambios no se recarga nada.
  - Deshacer y rehacer, seguidos de una randomización dependiente.
  - MT Gen7: el sorteo relee los movimientos y el borrador conserva la huella que leyó. En MT y tutores Gen7, dos sorteos sobre versiones distintas del archivo de movimientos se rechazan; sobre la misma, se guarda una sola huella.
  - Una tabla recargada con otro contenido después de verificarla deja caducada la propuesta que espera. También se rechaza si el contenido cambió y volvió al original (A → B → A), o si una tabla ausente al preparar está presente al aplicar. Las tablas intactas o recargadas con el mismo contenido no rechazan nada.
  - Un destino sin cambios modificado fuera antes de aplicar: no se escribe ni se registra.
  - Tiendas Gen7: el archivo de objetos se acredita con los bytes que parchea la vista previa, y no se acredita si solo se randomizan inventarios.
  - Dependencia modificada entre la vista previa y la aplicación: `StaleProposalException` o rechazo, sin escritura ni entrada.
  - Tabla ausente o ilegible: una operación nueva se detiene; una `legacy-int32` conserva su resultado y no la acredita.
  - Rutas heredadas: con la misma semilla dan los mismos bytes que antes del cambio en disco y pasan a `rules`. Sobre tablas equivalentes mantienen `seeded`. El orden por potencia de Level Up sigue recargando los movimientos.

`--seed-matrix-real <extracción verificada> <carpeta nueva>` (P1.3-E; datos reales, no CI) acredita por comparación binaria la reproducción `dr-seed-1` ([SEMILLAS_DR_SEED_1.md](SEMILLAS_DR_SEED_1.md#acreditación-binaria-p13-e)). Crea tres copias independientes de la extracción (sin enlaces; la fuente solo se lee y se comprueba intacta al final) con RomFS, los archivos de ExeFS que nombra `HeaderExeFS.bin` y las cabeceras de la raíz, y ejecuta con los servicios reales la secuencia de la familia: Personal, movimientos, Level Up, movimientos huevo, evoluciones, encuentros, entrenadores, estáticos, intercambios Gen6, MT (borrador Gen7 con dos sorteos y una edición manual), tutores (ORAS; borrador USUM), tiendas (flujos Gen7), Pickup, objetos de campo, Tótem BST (USUM), hierba aleatoria X/Y, una ruta `legacy-int32` y la herramienta de hashes CRO/CRR.
  - A: contextos nuevos con una maestra fija. B: los contextos que A registró, reproducidos explícitamente (los sorteos de un borrador uno a uno), reabriendo el proyecto antes de cada paso. C: otra maestra.
  - Compara por paso los archivos del historial (ruta, SHA-256 anterior y posterior) y, al final, manifiestos SHA-256 ordenados por archivo (`*-game-manifest.txt`); el historial y los puntos de restauración de cada copia quedan en `<copia>-state` y se listan aparte (`*-app-manifest.txt`).
  - En B deshace los dos últimos sorteos con punto de restauración, rehace el último deshaciendo su deshacer y los vuelve a ejecutar desde el registro; el manifiesto debe volver a ser el de A.
  - Escribe `matrix.txt` con la tabla por paso. No ejecuta el juego.

`--profile-integration-only` verifica los flujos que cruzan las fases del sistema de perfiles con proyectos sintéticos Ultra Sol/Ultra Luna, los ejecutores de producción y una reconstrucción sustituta:
  - editor → Historial V3 → Profile V2 → biblioteca → exportación → importación en otra biblioteca → plan y aplicación en otro proyecto (los bytes del editor) → Historial V3 → el mismo perfil, con la lista de aplicaciones del gestor, deshacer y rehacer;
  - el mismo perfil importado en el Batch desde un perfil: con las semillas del perfil, cada ROM reproduce el contenido del editor; con nuevas semillas y las mismas reglas, difieren; el informe repite una ROM sola; el origen solo se lee;
  - migración: entradas sin describir (como las de Preview 4) y un historial con solo un deshacer se rechazan con su motivo y la vía de la receta clásica; una receta con sus assets al lado los incorpora por SHA-256 sin cambiar identidades; el paquete opcional incluido solo se usa con el SHA-256 declarado y nunca sustituye otro archivo; un template creado guardado solo en `<receta>.assets` queda como omisión visible.

`--profile-migration-real <carpeta nueva> <entrada>…` (datos reales, no CI) prueba la actualización desde versiones anteriores sobre copias. Cada entrada es una carpeta de proyecto (solo se copia su historial: diario, extensión V3 y contenidos), un Global Template, un Profile V1 o un historial exportado. Con `plan=<extracción>`, planifica en esa extracción, sin escribir, cada perfil migrado de su familia.
  - Por cada historial: lectura sin reescritura, perfil (o rechazo con su motivo y la vía de la receta clásica), receta clásica desde el historial convertida en perfil, exportación e importación, una operación nueva tras actualizar (las entradas anteriores no cambian ni adquieren semillas) y su deshacer.
  - Por cada archivo: detección del formato como el gestor, ida y vuelta estricta, biblioteca privada y assets de su carpeta. Las recetas siguen legibles por la receta clásica.
  - Ninguna semilla registrada ni maestra fija del resultado falta en su origen. Los originales se comparan antes y después.

`--official-batch-real <extracción> <carpeta nueva> <perfil> [complemento]` (datos reales, no CI) genera dos ROMs Trimmed con un perfil oficial, como la vista de Batch, y comprueba que son distintas, que cada una tiene su guía con el catálogo, el complemento, la semilla del lote y su número de ROM, y que la extracción no cambia. Conserva las ROMs.

`--profile-apply-real <perfil> <extracción> <carpeta nueva>` (datos reales, no CI) aplica un perfil completo, una vez y con una semilla maestra nueva, sobre una copia de una extracción de X o Y, como el gestor. Comprueba que planifica, que se ejecutan todas las operaciones, que la integridad CRO/CRR queda correcta y que las mecánicas declaradas están instaladas; muestra topes, tiendas, precios de las mentas, mentas en el suelo y la huella de los objetos de campo, para comparar dos aplicaciones. La extracción solo se lee.

`--profile-batch-real <extracción> <carpeta nueva>` (Batch desde un perfil; datos reales, no CI) lee la extracción sin modificarla y compara su huella de contenido e historial antes y después. Con un Global Template convertido que randomiza movimientos por el motor heredado: A genera dos ROMs Trimmed con la semilla de lote 16122026; B vuelve a generar la ROM 2 sola desde el informe de A y compara su huella de contenido; C aplica el perfil con `ProfileRunner` a otra copia con las entradas de la ROM 1 y compara su contenido. Para caber en discos pequeños, cada `.3ds` se registra y se borra antes de la siguiente reconstrucción.

`--profile-v2-real <extracción verificada> <carpeta nueva>` (cierre de P1.4; datos reales, no CI) acredita Profile V2 sobre copias privadas de una extracción:
  - A: cada caso de editor de las suites sintéticas que aplica a ese juego, uno tras otro, como lo registra el editor (más los instaladores D4-B y D4-C con sus servicios de producción). Los que necesitan los datos originales van primero; la integridad CRO/CRR, al final.
  - B: el perfil construido desde el historial de A, planificado y ejecutado en una sola aplicación.
  - Por operación (por identidad): tipo, configuración (sin la contabilidad de los templates compuestos ni la procedencia de las semillas, e `AfterRandom` escrito como operación), semilla, contenidos y archivos escritos. Al final, los archivos del juego de A y B, y el perfil reconstruido desde B.
  - Escribe `MATRIZ-<familia>.md` y el manifiesto de A, que queda como candidata. No ejecuta el juego.

`--seed-matrix-rebuild <copia A> <imagen nueva> <reextracción nueva>` reconstruye una vez la copia como Full3DS, la reextrae y aplica `--seed-matrix-verify`. No compara contenedores `.3ds`.

`--seed-matrix-verify <copia A> <imagen existente> <reextracción existente>` comprueba una reconstrucción existente sin reconstruir:
  - la reextracción procede de esa imagen (SHA-256 de `extraction-manifest.json`);
  - RomFS y ExeFS coinciden archivo por archivo con la copia;
  - el ExHeader completo tiene la misma longitud, y solo puede cambiar el bit «`code.bin` comprimido» de 0x0D;
  - la cabecera NCCH, campo a campo, conserva la identidad; el código de creador es el `01` de CTRUtil;
  - el hash del ExHeader en la cabecera es el del ExHeader reextraído;
  - `plain` y logo coinciden.

`--seed-matrix-report <salida de --seed-matrix-real>` lee, sin escribir, los historiales de A, B y C:
  - para cada paso de C, si la variación se debe solo a la semilla (entradas idénticas a las de A) o también a los pasos anteriores;
  - las entradas de deshacer, rehacer y nueva ejecución registradas en B.

`--portable-history-only` verifica con tablas sintéticas de Ultra Sol/Ultra Luna y X/Y el historial portable: templates CSV de evoluciones, movimientos y estadísticas sin sus archivos; operaciones ordenadas con randomizaciones repetidas e intercaladas (un template previo vuelve a randomizarse, uno posterior se conserva; estadísticas antes de randomizar Pokémon); deshacer y reconstruir la secuencia; un Global Template intercalado ejecutado por pasos con el motor original (`LegacyBatch`) sobre un proyecto sintético; receta y perfil importados en proyectos limpios con dos semillas; cobertura parcial declarada (randomización sin configuración, «Excluir Shadow Tag» reproducido); historiales antiguos, parámetros repetidos, CSV de Batch sin ruta local y manipulaciones. No usa ROMs ni valida el juego.

`--portable-history-probe export <trabajo> <copia origen> <evoluciones.csv> <evoluciones2.csv> <movimientos.csv>`, `import <trabajo> <copia limpia> recipe|profile` y `batch <trabajo> <copia limpia> <salida nueva>` se ejecutan en procesos separados sobre copias privadas independientes. `export` copia los CSV a `<trabajo>/templates`, aplica un template de estadísticas y una randomización de Pokémon, un template de evoluciones, un Global Template intercalado (parche determinista de obediencia), el segundo template de evoluciones y el de movimientos, edita a mano, deshace una edición, reabre y guarda receta ordenada, historial y perfil en `<trabajo>/out`. Antes de `import` se borra `<trabajo>/templates`; `import` aplica la receta o el perfil con la aplicación real de Global Template en una copia limpia sin historial y compara evoluciones, movimientos, textos en español, `Battle.cro` y `code.bin` byte a byte con el origen. `batch` ejecuta dos lotes de una ROM con semillas distintas y compara los datos deterministas; con `PORTABLE_PROBE_REEXTRACT=1` también reextrae la primera ROM. Nunca escribe en las fuentes ni en los CSV originales; no ejecuta el juego.

`--undo-template-regression-only` verifica UndoOf con historial en memoria, archivos sintéticos temporales y lectura WPF fuera de pantalla. Comprueba exportación manual (ManualEdits y ManualOperation), cadenas de restauraciones, selección de snapshots, separación de hijos GlobalApplication entre recetas con acciones del mismo tipo y opciones recuperadas al reabrir. Informa todas las expectativas antes de fallar conjuntamente si quedan regresiones. No usa ROMs. Queda fuera del recorrido predeterminado; el CI la ejecuta explícitamente y rechaza un código de salida distinto de cero.

```powershell
# Compilar (el CI mantiene apphost: Global/Batch comprueba el ejecutable de LegacyBatch)
# Necesita la clave de compilación (LINEAS_DE_VERSION.md); sin ella se detiene con DR0001
dotnet build .\3DS.Progressive.Tests\3DS.Progressive.Tests.csproj -c Release -p:UseAppHost=true
# Ejecutar una suite
dotnet .\3DS.Progressive.Tests\bin\Release\net10.0-windows\3DS.Progressive.Tests.dll --synthetic-only
```

- **Sin opciones**: ejecuta la regresión sintética completa (XY, ORAS, SM y USUM) y, en Windows, también las comprobaciones WPF fuera de pantalla.
- `--synthetic-only`: la misma regresión sintética, sin las comprobaciones WPF.
- Cada comprobación imprime `PASS: …`. El primer fallo lanza una excepción y **detiene la suite**, así que un fallo puede ocultar otros posteriores.
- `--help`, `--list` o `-h`: lista las opciones con sus argumentos y si las ejecuta el CI. El listado sale de la tabla fija de `3DS.Progressive.Tests/RunnerCatalog.cs`, que hay que actualizar junto a `Program.cs` y este documento al añadir, renombrar o quitar una opción.
- La mayoría de las opciones exigen exactamente los argumentos indicados. Una opción desconocida o con otro número de argumentos imprime `Opción no reconocida o número de argumentos incorrecto: …`, sugiere `--help` y termina con código 2 sin ejecutar ninguna comprobación.
- Las comprobaciones "UI" renderizan fuera de pantalla: no equivalen a una prueba interactiva ni a una prueba dentro del juego.

## Suites sintéticas y de componentes (sin argumentos)

| Opción | Argumentos | En CI |
|---|---|---|
| `--batch-gen6-only` | — |  |
| `--batch80-only` | — |  |
| `--catch-batch-only` | — |  |
| `--editor-modules-only` | — |  |
| `--gen7-adjust-only` | — |  |
| `--general-manual-only` | — |  |
| `--global-apply-only` | — | sí |
| `--global-options-only` | — | sí |
| `--guidance-only` | — | sí |
| `--history-inspection-only` | — | sí |
| `--history-v3-only` | — | sí |
| `--profile-v2-only` | — | sí |
| `--profile-v2-conversion-only` | — | sí |
| `--profile-v2-history-only` | — | sí |
| `--profile-runner-only` | — | sí |
| `--profile-executors-only` | — | sí |
| `--profile-editors-only` | — | sí |
| `--profile-manual-only` | — | sí |
| `--profile-templates-only` | — | sí |
| `--profile-templates-review-only` | — | sí |
| `--profile-maps-only` | — | sí |
| `--profile-maps-review-only` | — | sí |
| `--profile-native-integrity-only` | — | sí |
| `--profile-native-review-only` | — | sí |
| `--profile-native-gameplay-only` | — | sí |
| `--profile-native-addons-only` | — | sí |
| `--profile-native-transversal-only` | — | sí |
| `--profile-accreditation-only` | — | sí |
| `--profile-manager-only` | — | sí |
| `--profile-batch-only` | — | sí |
| `--profile-regenerate-characterization-only` | — | sí |
| `--official-catalog-only` | — | sí |
| `--rom-analysis-only` | — | sí |
| `--level-guide-only` | — | sí |
| `--profile-integration-only` | — | sí |
| `--profile-gameplay-review-only` | — | no (incluida en la anterior) |
| `--profile-restore-review-only` | — | no (incluida en `--profile-maps-review-only`) |
| `--profile-manual-review-only` | — | no (incluida en `--profile-manual-only`) |
| `--profile-economy-only` | — | no (incluida en `--profile-manual-only`) |
| `--king-shield-only` | — | no (incluida en la suite sin opciones) |
| `--history-capture-only` | — | sí |
| `--seed-only` | — | sí |
| `--seed-integration-only` | — | sí |
| `--input-equivalence-only` | — | sí |
| `--transaction-races-only` | — | sí |
| `--undo-toctou-only` | — | sí |
| `--undo-template-regression-only` | — | sí |
| `--item-icons-only` | — |  |
| `--legacy-parity-only` | — | sí |
| `--manual-edits-only` | — |  |
| `--master-batch-only` | — |  |
| `--portable-history-only` | — | sí |
| `--levelup-power-only` | — | sí |
| `--pre-evolution-moves-only` | — | sí |
| `--parity-options-only` | — | sí |
| `--text-bank-only` | — | sí |
| `--template-tables-only` | — |  |
| `--trainer-mega-stone-only` | — | sí |
| `--trainer-move-power-only` | — | sí |
| `--trainer-move-power-reference` | — |  |
| `--native-gen6-only` | — |  |
| `--native-wild7-only` | — |  |
| `--nds-only` | — | sí |
| `--nds-map-layout-only` | — | matrices sintéticas de solo lectura; ejecución focalizada independiente |
| `--project-detector-only` | — | detector universal de proyectos: seis perfiles DS, checkpoints v1–v3, 3DS, Switch, rechazos, nombres engañosos y no modificación de las entradas; sintética, en el CI |
| `--universal-open-only` | — | apertura universal (B2): coordinador con anfitrión falso, recuperación 3DS sobre copias desechables, carreras y cierre del diálogo y la ventana principal real con los tres motores; sintética y fuera de pantalla |
| `--nds-project-format-only` | — | formato `.drproj` de proyectos DS persistentes: ida y vuelta, truncado y corrupción exhaustivos, límites, almacén en memoria, recuperación, transacción, identidad de la ROM y escala; sintética |
| `--nds-project-resilience-only` | — | resistencia de proyectos DS persistentes: 300 operaciones por perfil en los seis perfiles, con cierres y reanudaciones cada 20 y guardados que fallan en pasos al azar; estado recuperado y ROM exportada idénticos a los de una sesión sin proyecto; los seis estados del proyecto en el editor DS fuera de pantalla |
| `--nds-project-open-only` | — | apertura de ROM DS con su proyecto persistente: crear y reanudar, ROM movida o renombrada, copia de la ROM, proyecto de otra ROM, dos proyectos, versión más reciente, proyecto dañado con y sin copias, carpeta sin permiso de escritura, detección de `.drproj`, motor universal e importación de checkpoints; ROM sintéticas y sistema de archivos real |
| `--nds-project-transactions-only` | — | transacciones de proyectos DS persistentes: tras cada operación, la sesión viva, el proyecto reabierto y una sesión sin persistencia tienen los mismos bytes y exportan la misma ROM, en los seis perfiles; fallos del almacén, rechazos al asociar, Batch y Global Template sin archivos de proyecto, eventos; ROM sintéticas y sistema de archivos real |
| `--nds-project-store-only` | — | almacén en disco de proyectos DS: contrato, fallos inyectados en cada paso, fallos reales (archivo retenido, solo lectura, sin permiso de escritura), procesos hijo terminados a mitad de un guardado, concurrencia entre procesos, modificación externa y recuperación; sistema de archivos real en una carpeta temporal |
| `--nds-npc-script-only` | — | lector/escritor mínimo de scripts, patrón de la enfermera, scripts compartidos, checkpoint v3; sintética |
| `--nds-npc-structure-only` | — | operaciones estructurales de NPC (registro, NARC, checkpoint v2, política); sintética |
| `--nds-npc-drag-only` | — | planificación y matemática del arrastre de NPC (sin WPF); sintética |
| `--nds-map-terrain-only` | — | lector de terreno `land_data`, consulta espacial y superposición; sintética |
| `--nds-map-props-only` | — | lector de map props (posición e ID de modelo) y modelo de la capa; sintética; sí |
| `--nds-map-canvas-only` | — | modelo espacial puro del lienzo DS de solo lectura; sin WPF |
| `--nds-events-only` | — | incluida también en `--nds-only` |
| `--nds-map-render-ui-only` | — | capa Modelos/texturas del editor con recursos sintéticos: desactivada por defecto, render en segundo plano, vuelta exacta a la vista esquemática y aviso; sí |
| `--map3ds-gen7-only` | — | matriz de mundo Gen7 (`TR`), texturas GFL2 y adaptador USUM de solo lectura con datos sintéticos; sí |
| `--map3ds-render-only` | — | lector H3D (BCH): decodificación PICA y ETC1, transformación UV, mallas y tiras, versiones admitidas, y rasterizador cenital Gen6 con modelos sintéticos; sí |
| `--map3ds-render-ui-only` | — | capa «Modelos/texturas» del editor 3DS con un adaptador de prueba: desactivada por defecto, render en segundo plano con caché, eventos encima y vuelta a la vista esquemática; sí |
| `--map3ds-gen6-ui-only` | — | editor de mapas 3DS fuera de pantalla con el adaptador sintético: lista de zonas, marcadores, selección en mapa y lista, capas, eventos sin dibujar y ausencia de controles de escritura; sí |
| `--map3ds-trainer-facing-only` | — | orientación y visión de entrenadores 3DS: valores Gen6 0–3 y alcance (0x0C/0x0E), rotación de entrenadores USUM (cuaternión), escritura byte a byte, rechazos (rutas, formas no centradas, valores sin verificar) y propiedades; sintética; sí |
| `--map3ds-nurse-only` | — | «Añadir enfermera» Gen6: plantilla tomada de la enfermera del propio juego (script 2100, modelo único y quieta), inserción de un registro tras el último NPC conservando los demás registros, el script de entidades y las demás partes, rechazos (plantilla, dirección, casilla, recuento) validación de la casilla (ocupada, sin bloque, máximo de NPC, zonas sin casillas) y lista de modelos del área (entrada copiada del juego, añadida solo si falta, lista ilegible o llena); sintética; sí |
| `--map3ds-nurse-ui-only` | — | botón y panel «Añadir enfermera» del editor 3DS: casilla por clic, vista previa sin escritura, dirección, guardado a través del proyecto y selección de la enfermera nueva; sí |
| `--map3ds-reminder-ui-only` | — | panel compartido del recordador con acreditación sintética: botón, coordenadas, clic, orientación, vista previa diferenciada, invalidación al editar, guardado delegado y selección; oculto sin acreditación y en ORAS/Gen7. No acredita persistencia ni servicio jugable; sí |
| `--map3ds-reminder-only` | — | Recordador: perfiles X/Y independientes, rechazo de revisiones no acreditadas y cabeceras contradictorias, cabeceras/huellas y bloqueos de dependencias; plantilla sintética de zona 034/NPC 2, campos/scripts, juegos excluidos, casillas/colisiones, límites, modelos, planificación sin escritura, inserción/reapertura, preservación y convivencia con enfermera; sí |
| `--map3ds-catch-zones-only` | — | zonas de captura X/Y y OR/AS: valores por familia (hierba X/Y `0x20002004`, OR/AS `0x20004004`; tabla 0x188/0x104; 4/5 partes), copia compartida EN de OR/AS, mapa de zonas de la matriz (10×10 casillas), dueño de cada casilla, usos de cada bloque, pintar solo suelo `0x20` → `0x20002004` byte a byte, añadir la tabla de encuentros (parte 3 del ZO) a una zona sin tabla, rechazos (otra zona, muros, hierba, eventos, bloques repetidos, OR/AS), relectura y hierba normal X/Y sin Pokémon o con cabecera deshabilitada (solo ese grupo, semilla, historial, deshacer); sintética; sí |
| `--map3ds-catch-zones-ui-only` | — | panel «Zona de captura» del editor 3DS: casillas por clic o rectángulo, origen de la tabla, vista previa obligatoria (con la hierba X/Y preparada), guardado a través del proyecto; sí |
| `--map3ds-gen7-catch-zones-only` | — | zonas de captura de Ultra Sol/Ultra Luna: regiones de encuentro (ED parte 6: registro de 28 B con tabla y máscara de atributos de suelo, caja o cilindro), paquetes ED/EA reconstruidos byte a byte (también EA vacío), añadir región y tabla, casillas de hierba 0x1F, fuentes de tablas de hierba del juego, plan de la caja, rechazos (otro suelo, sin fuente, áreas de varias zonas) y relectura; sintética; sí |
| `--map3ds-gen7-visible-grass-only` | — | hierba visible de Ultra Sol/Ultra Luna: paquete de bloque (8 partes, datos en 0x80, partes alineadas a 0x80) reconstruido byte a byte, secciones del modelo GFL2, reconocimiento del modelo `Map07_encgrass01`, rechazos (otra estructura, datos tras las secciones, bloque con hierba, plantilla de varias manchas); sintética; sí |
| `--map3ds-gen7-grass-editor-only` | — | hierba visible en el editor USUM: modelo GFL2 sintético leído por el lector del proyecto, plantillas con nombre legible y texturas del área, plan centrado en una casilla, bloque escrito, rechazos (sin texturas, bloque con hierba, fuera del bloque, sin suelo, varios niveles), una copia desplazada no es otra plantilla, casillas con hierba visible e imagen de vista previa; sintética; sí |
| `--map3ds-gen7-grass-editor-ui-only` | — | panel «Añadir hierba visible»: botón solo en USUM con proyecto, plantillas, clic y vista previa (modelo real, superficie, bloque y suelo admitido), sitio no válido, guardado, deshacer, área sin texturas y compatibilidad con el panel de zona de captura; sí |
| `--map3ds-gen7-nurse-only` | — | enfermera de Ultra Sol/Ultra Luna: plantilla de las enfermeras de los Centros (modelo 66, script 5030, CP del modelo), regla del inicio de datos del paquete «AC», plan, registro movido y girado con la curación de Lylia (script común 30571), NPC y partes intactos, modelo añadido o ya cargado, rechazos (ocupada, NPC delante, warp, sin suelo, varias zonas, área llena), enfermeras distintas no se copian, segunda enfermera, cruce de un paso con una valla; sintética; sí |
| `--map3ds-gen7-nurse-ui-only` | — | panel «Añadir enfermera» en USUM: botón con proyecto, vista previa con el modelo del área, casilla ocupada y guardado; sí |
| `--map3ds-gen7-catch-zones-ui-only` | — | panel «Zona de captura» en USUM: tablas de hierba del juego como origen, vista previa, guardado y suelo no válido; sí |
| `--map3ds-trainer-facing-ui-only` | — | panel «Orientación y visión» del editor 3DS: dirección y alcance en Gen6, ángulo libre en USUM, flecha y casillas de visión, vista previa sin escritura y guardado a través del proyecto; sí |
| `--map3ds-gen6-only` | — | lectores de mapas Gen6 (paquetes ZO/MM/GR, entidades, matriz y rejilla de permisos) con archivos sintéticos; adaptador de solo lectura; sí |
| `--nds-event-editing-only` | — | edición de objetos de fondo, warps y activadores: escritura byte a byte, destinos, campos protegidos, checkpoint v5 y proyecto con lector 3; sintética; sí |
| `--nds-event-editing-ui-only` | — | panel contextual de objetos, warps y activadores, arrastre en el mapa y guardado; sí |
| `--nds-gen4-profile-only` | — | perfiles de mapas y eventos Gen4 (Platino CPUE/1, Diamante ADAE/5): rutas, huellas, campos escribibles, rechazo de NPC nuevos y de scripts añadidos en Diamante, checkpoints con su juego, exportación y detector; sintética; sí |
| `--nds-gen4-profile-ui-only` | — | editor de eventos con una sesión de Diamante: título, aviso sin controles de NPC nuevos, direcciones de interacción propias y vista previa sin escritura; sí |
| `--nds-gen4-hgss-only` | — | perfil de HeartGold IPKE/0: cabeceras Johto, `land_data` con sección de sonido, modelos interiores, Poké Ball del suelo como objetos de suelo, visión hasta 7, interacción 0–4, sin NPC nuevos, checkpoints, exportación, restauración y detector; Platino y Diamante sin cambios; sintética; sí |
| `--nds-gen4-hgss-ui-only` | — | editor de eventos con una sesión de HeartGold: título, sin controles de NPC nuevos, Poké Ball con los objetos y sin orientación, visión hasta 7 y vista previa sin escritura; sí |
| `--nds-gen5-black-only` | — | lector Gen5 de Pokémon Negro IRBO/0: cabeceras de 48 bytes, matrices u32, archivos de eventos 20/36/20/22 con cola conservada, warps en dieciseisavos, raíles y warps especiales bloqueados, Poké Ball por script, visión y dirección de interacción no escritas, colisión de permisos, modelo de terreno, checkpoints, exportación, restauración y detector; sintética; sí |
| `--nds-gen5-black-ui-only` | — | editor de eventos con una sesión de Negro: título, sin controles de NPC nuevos, giro de entrenador sin visión, NPC de raíl con motivo, dirección de interacción sin interpretar; sí |
| `--nds-gen5-white-only` | — | perfil de Blanco IRAS/0: identidad, valores de Negro salvo identidad y scripts, mismas lecturas, escrituras y bloqueos, rechazo de tablas no acreditadas, checkpoints no cruzados con Negro, exportación, restauración y detector; sintética; sí |
| `--nds-gen5-white-ui-only` | — | editor de eventos con una sesión de Blanco: título e introducción, sin controles de NPC nuevos, giro previsto sin escritura; sí |
| `--nds-gen5-white2-only` | — | perfil de Blanco 2 IRDO/0 y límite de identificadores de mapa por número de cabeceras (fixture de 610 cabeceras): mapa 605, sobrecargas de Gen4 intactas, edición, checkpoint, exportación y restauración más allá de 593, detector con rechazo de Negro 2; sintética; sí |
| `--nds-gen5-white2-ui-only` | — | editor de eventos con una sesión de Blanco 2: título, 610 mapas en la lista, el mapa 605 en el lienzo; sí |
| `--nds-gen5-buildings-only` | — | edificios Gen5 (solo lectura): perfiles por juego, regla área → paquete de Negro/Blanco y de Blanco 2, estaciones, tabla de edificios (id big-endian), paquetes AB (mitades, duplicados idénticos y ambiguos, rechazos), colocación (giro y Z invertida), avisos de lo que no se dibuja, terreno solo sin archivos y pasada translúcida del renderizador (desactivada fuera de Gen5); sintética; sí |
| `--nds-gen5-buildings-ui-only` | — | selector de estación de la vista gráfica: visible solo con edificios Gen5, cambia la vista previa sin escribir la ROM ni la sesión; sí |
| `--nds-map-render-only` | — | lectores NSBTX/NSBMD, rasterizador cenital y resolvedor de recursos de mapa con archivos Nitro sintéticos; sí |
| `--nds-trainer-vision-only` | — | orientación y visión de entrenadores existentes: contratos del motor, escritura byte a byte, checkpoints v1–v4, proyecto (lector 2) y geometría de la visión; sintética; sí |
| `--performance-only` | — |  |
| `--pickup-only` | — |  |
| `--pokefeur-only` | — |  |
| `--rebuild-cache-only` | — | incluye la validación sintética del ExHeader de la reconstrucción .3DS |
| `--rebuild-stability-only` | — | sí |
| `--remote-sprites-only` | — |  |
| `--requested-only` | — |  |
| `--shiny-batch-only` | — |  |
| `--single-purchase-only` | — |  |
| `--sm-marts-only` | — |  |
| `--starter-text-only` | — |  |
| `--statics7-batch-only` | — |  |
| `--swsh-expansion-only` | — |  |
| `--swsh-only` | — | sí |
| `--swsh-parity-only` | — | sí |
| `--swsh-rom-analysis-only` | — | sí |
| `--nds-rom-analysis-only` | — | sí |
| `--nds-official-only` | — | sí |
| `--nds-upr-only` | — | sí |
| `--synthetic-only` | — | sí |
| `--template-feedback-only` | — |  |
| `--template-latest-only` | — |  |
| `--template-studio-only` | — |  |
| `--text-classification-only` | — |  |
| `--text-commands-only` | — |  |
| `--text-search-only` | — |  |
| `--title-movies-only` | — |  |
| `--titles6-only` | — |  |
| `--tm6-compatibility-only` | — |  |
| `--tm7-text-only` | — |  |
| `--trades6-only` | — |  |
| `--tutors6-only` | — |  |

`--transaction-races-only` verifica H2/H3 en Windows/NTFS con binarios sintéticos temporales y oplocks: Commit, rollback y Recover ante escritores externos, procesos hijos interrumpidos o matados a mitad, calibraciones sin escritor, journals anteriores y compatibilidad de metadatos. Imprime bytes, SHA-256, secuencia y estado residual de todos los casos antes de exigir las invariantes conjuntamente. La versión corregida con guardados individuales registra **90 correctas y 0 fallidas**; la versión investigada registraba 18 y 8. El modo interno `--interrupt-transaction-races <raíz> [modo]` exige una raíz sintética propia bajo TEMP. Reproducción: [REPRODUCCION_H2_H3_20261104.md](REPRODUCCION_H2_H3_20261104.md). Corrección, resultados y límites: [CORRECCION_H2_H3_20261104.md](CORRECCION_H2_H3_20261104.md). Guardados sin journal explícito y recuperación: [H2_H3_GUARDADOS_INDIVIDUALES_20261104.md](H2_H3_GUARDADOS_INDIVIDUALES_20261104.md). Los modos internos admitidos son `commit`, `recover`, `commit-vacated`, `standalone-vacated`, `standalone-recover`, `garc`, `garc-reader` y `standalone-writer`; un modo desconocido termina con código 2 antes de acceder a la raíz.

`--undo-toctou-only` es una regresión aislada para Windows y un sistema de archivos local con soporte de oplocks. Usa dos archivos temporales sintéticos y pausa la apertura de una copia de restauración mediante un oplock; modifica el destino después de validar su `AfterSha256` y antes de capturarlo para la transacción. No usa ROMs ni esperas temporizadas. Los límites de espera solo detectan bloqueos del mecanismo. El resultado esperado es rechazo, conservación de ambos archivos (incluida la edición externa) e historial idéntico byte a byte. La prueba informa los cuatro resultados antes de exigirlos conjuntamente. Queda fuera del recorrido predeterminado; el CI la ejecuta explícitamente con esta opción.

`RestorePoints.Undo` compara con `AfterSha256` los mismos bytes capturados que entrega a `FileChange`, antes de llamar a `ProjectHistory.Commit`. Una discrepancia durante esa preparación rechaza el conjunto sin escribir archivos ni historial. Esto cierra la ventana entre el preflight `WhyNot` y la captura. Después, `FileTransaction.Commit` retiene todos los destinos, comprueba el fingerprint por ese mismo handle y los reemplaza sin soltarlos, con relectura y rollback; las garantías y sus límites están en [CORRECCION_H2_H3_20261104.md](CORRECCION_H2_H3_20261104.md). La regresión de esta opción verifica solo la ventana de preparación de Undo.

`--mart-layout-ui-only [carpeta de capturas] [extracción USUM]` abre Tiendas en la ventana principal real, fuera de pantalla, para Sol/Luna (Shop.cro sintético), X/Y (tabla ampliada) y ORAS (tabla fija), y para Ultra Sol/Ultra Luna si se pasa una extracción (solo se lee su `Shop.cro`). Con los tamaños lógicos de 1920×1080 al 100, 125 y 150 %, 1366×768 al 100 y 125 %, 1024×640 y la ventana mínima (900×480), comprueba la disposición en tres columnas (lista de tiendas, inventario y acciones) o la compacta, que ningún control salga por la derecha, que la tabla conserve alto y no necesite desplazamiento horizontal, que «Generar vista previa» y «Aplicar y verificar» queden fijos y visibles, y que elegir una tienda normal o BP en la lista muestre su tabla. Con carpeta de capturas guarda una imagen por juego y tamaño, renderizada a la escala correspondiente. No sustituye la comprobación interactiva de foco, contraste y DPI.

`--rebuild-marts-ui-only` incluye la regresión de HistoryView: habilitar «Deshacer este cambio» tras la comprobación automática/manual, deshabilitarlo durante bloqueos anidados o ante cambios externos y retirar suscripciones al descargar la vista. Usa un HwndSource WPF fuera de pantalla y archivos sintéticos. Casos y resultados: [HISTORY_UNDO_BUTTON_20261105.md](HISTORY_UNDO_BUTTON_20261105.md).

## Suites de interfaz WPF fuera de pantalla (sin argumentos)

| Opción | Argumentos | En CI |
|---|---|---|
| `--all-ui-only` | — |  |
| `--global-apply-ui-only` | — |  |
| `--interaction-lock-only` | — | sí |
| `--rebuild-marts-ui-only` | — | sí |
| `--mart-layout-ui-only` | 0 a 2 (carpeta de capturas, extracción USUM opcional) | sí |
| `--nds-ui-only` | — | sí |
| `--nds-events-ui-only` | — | sí |
| `--nds-trainer-vision-ui-only` | — | sí |
| `--nds-map-canvas-ui-only` | — | sí |
| `--nds-map-terrain-ui-only` | — | sí |
| `--nds-map-props-ui-only` | — | sí |
| `--nds-npc-drag-ui-only` | — | sí |
| `--nds-npc-structure-ui-only` | — | sí |
| `--nds-npc-script-ui-only` | — | sí |
| `--requested-ui-only` | — | sí |
| `--swsh-ui-only` | — | sí |
| `--template-feedback-ui-only` | — | sí |
| `--template-latest-ui-only` | — | sí |
| `--template-studio-ui-only` | — | sí |
| `--text-classification-ui-only` | — | sí |
| `--text-commands-ui-only` | — | sí |
| `--tm-default-ui-only` | — |  |
| `--utility-ui-only` | — |  |
| `--visual-redesign-only` | — | sí |
| `--visual-audit` | 1 a 3 (carpeta de capturas, extracción opcional o `-`, y un solo juego: `USUM`, `SM`, `ORAS` o `XY`) | sí |
| `--visual-audit-ds` | 2 o más (carpeta de capturas y ROM de DS) |  |
| `--visual-audit-bdsp` | Carpeta de capturas y extracción 1.3.0 |  |
| `--ui-text-only` | — | sí |
| `--trainer-power-probe` | ROM de DS o extracción 1.3.0 |  |

`--global-apply-ui-only` es un alias de `--global-apply-only`.

Con una extracción del mismo juego, `--visual-audit` copia a la fixture su `code.bin`, sus CRO y su ExHeader (solo los lee), para que se abran las tarjetas que cambian el programa. `--visual-audit <carpeta> [extracción o -] [juego]` abre la ventana principal real fuera de pantalla, con el despachador activo, para X/Y, ORAS, Sol/Luna y Ultra Sol/Ultra Luna. Usa los tamaños lógicos de pantallas habituales: 1280×800 al 100 %, 1920×1080 al 125 % y al 150 %, y 1366×768 al 125 %. La variable `VISUAL_AUDIT_SIZES` limita los tamaños.

Recorre:
- todas las secciones y sus pestañas;
- las herramientas que se abren desde los hubs («Abrir …»);
- las tablas que se abren desde una sección;
- cada ventana o diálogo que aparece: se captura y se cierra.

Pone en edición una celda de texto y otra de lista de las tablas. Guarda una captura de cada estado, `issues.txt` y `warnings.txt`.

Falla si encuentra:
- controles solapados o botones pegados;
- texto que no cabe o cortado por abajo;
- controles recortados por su contenedor o que se salen por la derecha;
- texto con contraste menor que el de WCAG AA;
- fondos claros del sistema;
- editores de celda con el aspecto del sistema;
- errores al abrir una vista.

El texto acortado con «…» es un aviso y no hace fallar la auditoría. Tiendas y BP de USUM necesita el `Shop.cro` de una extracción real (segundo argumento, que solo se lee); sin él esa sección se omite y queda un aviso.

También abre el panel de opciones de randomizado de cada editor de registros, con todas sus pestañas, y despliega el Inspector cuando una ventana estrecha lo pliega.

`--visual-audit-ds <carpeta> <rom> [rom…]` hace lo mismo con el espacio de Nintendo DS y volcados reales, que solo se leen (se comprueba su SHA-256). Recorre cada sección, sus opciones, Mecánicas con cada subpágina, Global Template, Historial y las tablas de Level Caps y Trainer Move Rules.

`--visual-audit-bdsp <carpeta> <extracción>` hace lo mismo con Diamante Brillante o Perla Reluciente y comprueba que la extracción no cambia.

`--ui-text-only` lee los textos compilados de la aplicación y falla si alguno nombra otros programas o componentes internos, o no tutea. Los identificadores guardados en historiales y perfiles se listan aparte y no cambian.

## Comprobaciones con datos reales, copias y probes (requieren rutas)

Necesitan extracciones, ROMs o carpetas de salida. Los argumentos concretos (entrada, salida, semilla…) se definen en la línea correspondiente de `Program.cs` y en la clase de comprobación que invoca. Usar siempre **copias aisladas y rutas de salida nuevas**; nunca la extracción original, la SD ni mods instalados.

| Opción | Argumentos | En CI |
|---|---|---|
| `--arm-audit-export` | exactamente 2 |  |
| `--audit-catch-templates` | exactamente 2 |  |
| `--check-catch-batch-real-copies` | 2 o más |  |
| `--check-catch-real-copies` | 2 o más |  |
| `--check-full-batch-real` | 2 o más |  |
| `--check-marts6-full-batch-real` | 2 o más |  |
| `--check-marts7-full-batch-real` | 2 o más |  |
| `--check-master-full-batch-real` | 2 o más |  |
| `--check-real-rebuild-roundtrip` | 2 o más |  |
| `--check-shiny-independent-copies` | 2 o más |  |
| `--check-statics7-full-batch-real` | 2 o más |  |
| `--check-title-movie-roundtrip` | exactamente 2 |  |
| `--check-trades6-package-copy` | exactamente 3 |  |
| `--check-tutors6-full-batch-real` | 2 o más |  |
| `--check-tutors6-independent-copies` | 2 o más |  |
| `--check-tutors7-full-batch-real` | 2 o más |  |
| `--description-preview-fonts` | opcionales |  |
| `--diagnose-text-catalogue` | exactamente 1 |  |
| `--export-local-english-for-text-research` | 2 o más |  |
| `--extract-independent-image` | exactamente 2 |  |
| `--official-catalog-author` | 10 u 11 (salida y trabajo nuevos, 8 extracciones limpias, `relearner`) |  |
| `--official-catalog-evidence` | 10 u 11 (catálogo, trabajo nuevo, 8 extracciones limpias, capturados) |  |
| `--official-catalog-relearner` | exactamente 3 (trabajo nuevo, US, UM) |  |
| `--official-catalog-manager` | 5 (trabajo nuevo, X, OR, Sol, UM) o 9 (trabajo nuevo y los ocho títulos) |  |
| `--official-batch-real` | 3 o 4 (extracción limpia, carpeta nueva, perfil, complemento) |  |
| `--gen7-adjust-real` | exactamente 2 |  |
| `--interrupt-save-check` | exactamente 1 |  |
| `--nds-gen5-probe` | 1 o más |  |
| `--portable-history-probe` | `export` + 5 · `import` + 3 · `batch` + 3 |  |
| `--nds-data-probe` | 2 o más |  |
| `--nds-gen4-probe` | 2 o más |  |
| `--nds-map-layout-probe` | `<informe JSON nuevo> <ROM privada Platino CPUE/1>` | solo lectura; no copia ni exporta ROM |
| `--nds-map-terrain-probe` | `<informe JSON nuevo> <ROM privada Platino CPUE/1>` | solo lectura; no copia ni exporta ROM |
| `--nds-map-props-probe` | `<informe JSON nuevo> <ROM privada Platino CPUE/1>` | solo lectura; no copia ni exporta ROM |
| `--nds-map-props-ui-probe` | `<carpeta nueva> <ROM privada Platino CPUE/1>` | editor de eventos real fuera de pantalla sobre una copia; capturas; sin escrituras |
| `--nds-npc-structure-probe` | `<carpeta nueva> <ROM privada Platino CPUE/1>` | copia la fuente a la carpeta nueva; no modifica la original |
| `--rerandomize-cycle-probe` | `<carpeta nueva de salida> <imagen .3ds/.cxi reconstruida> [<Global Template>]` | dos ciclos de extracción, edición y reconstrucción sobre copias; la imagen de origen no cambia; documentación: [REEXTRACCION_3DS_CXI.md](REEXTRACCION_3DS_CXI.md) |
| `--project-detector-probe` | `<carpeta nueva de informe> <ruta> [<ruta>…]` | detecta cada archivo o carpeta, comprueba que no cambia (SHA-256 o instantánea) y abre los candidatos DS y Switch con su motor; solo lectura; documentación: [DETECTOR_PROYECTOS_B1.md](DETECTOR_PROYECTOS_B1.md) |
| `--universal-open-live-probe` | `<carpeta nueva de informe> <ruta> [<ruta>…]` | **interactiva**: abre cada ruta, en orden, desde el botón único «Abrir proyecto» con ratón y teclado reales (SendInput); necesita un escritorio desbloqueado; solo lee las entradas y comprueba que no cambian |
| `--nds-project-resilience-probe` | `<carpeta nueva de salida> <operaciones 20-5000> <ROM DS> [<ROM DS>…]` | la resistencia de `--nds-project-resilience-only` con volcados privados en solo lectura (los proyectos se escriben en la carpeta de salida) |
| `--nds-project-transactions-probe` | `<carpeta nueva de salida> <ROM DS> [<ROM DS>…]` | la equivalencia de `--nds-project-transactions-only` con volcados privados en solo lectura (el proyecto se escribe en la carpeta de salida); en Platino, además, eventos con script añadido y conflicto de scripts |
| `--nds-project-store-probe` | `<carpeta nueva en el disco que se quiere probar>` | las mismas comprobaciones de `--nds-project-store-only` en la carpeta indicada (por ejemplo, en el disco donde están las ROM); la carpeta se crea y se borra |
| `--nds-project-store-child` | `<modo> <proyecto> …` | uso interno: procesos hijo de `--nds-project-store-only` |
| `--nds-project-save-bench` | `<carpeta nueva de salida> <randomizaciones 1-200> <ROM DS> [<ROM DS>…]` | coste de confirmar una edición manual a medida que crece el historial (tras 0, 1, 5, 10, 20, 30, 40… randomizaciones completas), sus partes (serializar, verificar, leer) y la reapertura; volcados privados en solo lectura, proyectos en la carpeta de salida |
| `--nds-project-measure` | `<carpeta nueva de informe> <ROM DS> [<ROM DS>…]` | mide tamaño y coste de persistir operaciones representativas (instantánea completa frente a registro incremental) en copias privadas; solo lectura |
| `--nds-npc-script-probe` | `<carpeta nueva> <ROM privada Platino CPUE/1>` | copia la fuente; copia la enfermera de Jubileo a Hojaverde, exporta, reabre y restaura; añade una enfermera desde la plantilla de la ROM en la Ruta 201 y restaura |
| `--nds-live-ui-probe` | `<ROM privada Platino CPUE/1> <carpeta nueva> <ancho> <alto>` | **interactiva y local**: abre una ventana real y usa ratón y teclado reales (SendInput) sobre una copia; requiere el escritorio desbloqueado; no se ejecuta en CI |
| `--nds-events-probe` | `<salida nueva> <ROM privada Platino CPUE/1>` |  |
| `--nds-map-render-gallery-probe` | `<carpeta nueva> <ROM privada Platino CPUE/1> [nombres internos…]` | solo lectura: renderiza ciudades, interiores, cuevas y rutas con los eventos encima y mide bloques, triángulos, tiempo y alineación con las colisiones; guarda un PNG por mapa (privado) |
| `--nds-map-render-ui-probe` | `<carpeta nueva> <ROM privada Platino CPUE/1>` | editor fuera de pantalla con la capa gráfica sobre Hojaverde; guarda la captura (privada) en la carpeta |
| `--map3ds-gen7-ground-probe` | `<carpeta nueva> <carpeta extraída de Ultra Sol/Ultra Luna> <área> <píxeles por bloque>` | solo lectura: compara la cobertura de la geometría visual con la de la colisión de suelo (parte 6), muestra las variantes de la matriz y guarda imagen visual, de colisión y superpuesta (privadas) |
| `--map3ds-gen7-warps-probe` | `<carpeta extraída de Ultra Sol/Ultra Luna>` | solo lectura: resuelve el destino de todos los warps (zona → área → warp con ese evento) y cuenta destinos encontrados, retornos verificados, llegadas cercanas y transiciones |
| `--map3ds-gen7-npc-move-probe` | `<copia de Ultra Sol/Ultra Luna dentro de una carpeta de pruebas> <área> <n.º de NPC>` | **escribe en la copia**: busca una casilla vecina válida, previsualiza (sin escribir), mueve el NPC con el historial, reabre, comprueba que el resto del área y los demás miembros del GARC son idénticos, deshace (GARC idéntico) y deja el movimiento aplicado para la prueba jugable |
| `--map3ds-gen7-npc-move-rebuild` | `<copia con el movimiento> <imagen 3DS nueva> <carpeta nueva de reextracción> <área> <n.º de NPC> <x> <y>` | reconstruye la copia, verifica la imagen con la reextracción y comprueba que el NPC sigue en la casilla nueva |
| `--map3ds-gen7-ui-probe` | `<carpeta nueva> <carpeta extraída de Ultra Sol/Ultra Luna> <área> [diagnostico]` | solo lectura: abre el editor fuera de pantalla en un área real con la capa gráfica y los eventos, espera al render y guarda la captura (privada) |
| `--map3ds-gen7-render-probe` | `<carpeta nueva> <carpeta extraída de Ultra Sol/Ultra Luna> <mundo> <píxeles por bloque>` | solo lectura: dibuja un mundo con sus modelos y texturas reales (PNG privado), lee los modelos y texturas de todos los mundos y comprueba que los GARC de origen no cambian |
| `--map3ds-gen6-render-probe` | `<carpeta nueva> <carpeta extraída de X/Y u OR/AS> <zona> <píxeles por bloque>` | solo lectura: dibuja todos los bloques de una zona con sus modelos y texturas reales (PNG privado) y lee todos los modelos GR usados y todas las texturas de área de la copia |
| `--map3ds-gen6-ui-probe` | `<carpeta nueva> <carpeta extraída de X/Y u OR/AS> <zona> [graficos]` | solo lectura: abre el editor fuera de pantalla sobre una zona real (con `graficos`, activa la capa de modelos y espera al render) y guarda la captura (privada) |
| `--map3ds-npc-move-rebuild` | `<copia con el movimiento> <imagen 3DS nueva> <carpeta nueva de reextracción> <zona> <npc> <x> <y>` | reconstruye la copia (3DS completa), verifica la imagen con la reextracción y comprueba que el NPC sigue en la casilla nueva; no prueba el juego |
| `--map3ds-npc-move-probe` | `<copia de trabajo X/Y u OR/AS dentro de una carpeta de pruebas> <zona> <npc> <x> <y>` | **escribe en la copia**: previsualiza (sin escribir), mueve el NPC con el historial, reabre desde disco, comprueba que solo cambia su posición y que las demás zonas son idénticas, deshace (GARC idéntico al original) y deja el movimiento aplicado para la prueba jugable |
| `--map3ds-trainer-facing-probe-gen6` | `<copia> <zona> <npc> <grados> [alcance]` | copia X/Y u OR/AS dentro de una carpeta de pruebas: vista previa, guardado, reapertura, solo 0x0C–0x0F cambiados, demás zonas idénticas, deshacer y cambios externos; deja el cambio aplicado |
| `--map3ds-trainer-facing-probe-gen7` | `<copia> <área> <n.º de entrenador> <grados>` | copia USUM dentro de una carpeta de pruebas: igual que la anterior con restauración por miembro original; deja el cambio aplicado |
| `--map3ds-add-nurse-probe` | `<copia> <zona> <x> <y> [grados]` | copia X/Y u OR/AS dentro de una carpeta de pruebas: vista previa, guardado, reapertura con la enfermera (script 2100), resto de registros y partes idénticos, demás zonas idénticas, lista de modelos del área con la enfermera y las demás idénticas, deshacer de los dos archivos y cambios externos; deja la enfermera añadida. Con `x` = -1 solo lista la zona (o todas con zona -1) |
| `--map3ds-add-nurse-rebuild` | `<copia> <imagen> <reextracción> <zona> <x> <y>` | reconstruye la imagen 3DS y comprueba la enfermera y la lista de modelos en la reextracción; con `-` solo busca en la imagen el archivo de zonas y la lista de modelos editados byte a byte |
| `--map3ds-catch-zone-probe` | `<copia> <zona> <x1> <y1> <x2> <y2> <origen> [--sin-dejar]` | copia X/Y u OR/AS dentro de una carpeta de pruebas: vista previa, guardado, reapertura con las casillas y la tabla, solo esas casillas y esa zona cambiadas, editor de encuentros con una ubicación más si se creó la tabla, copia compartida EN de OR/AS idéntica a todas las zonas, deshacer de los dos archivos y editor con datos antiguos; deja el cambio aplicado salvo con `--sin-dejar` |
| `--map3ds-catch-zone-rebuild` | `<copia> <imagen>` | reconstruye la imagen 3DS y busca en ella byte a byte el archivo de zonas y el de bloques |
| `--map3ds-gen7-catch-zone-probe` | `<copia> <área> <x1> <y1> <x2> <y2> <origen>` | copia USUM dentro de una carpeta de pruebas: la hierba 0x1F del rectángulo recibe una región con la tabla de origen (área×1000+tabla); vista previa, guardado, reapertura, solo cambian los miembros de eventos y tablas del área, editor de encuentros, restauración exacta y editor con datos antiguos; deja el cambio aplicado |
| `--map3ds-gen7-grass-editor-probe` | `<copia> <área> <x> <y> <plantilla>` | copia de pruebas, a través del editor: panel, plantilla, clic, vista previa sin escritura (y captura PNG), guardado (solo el bloque destino), reapertura con la hierba, zonas de captura iguales, deshacer desde el panel byte a byte y reapertura sin la hierba |
| `--map3ds-gen7-grass-scan` | `<raíz> <área> <plantilla> <paso>` | solo lectura: centros donde la plantilla se puede colocar, por bloque, y motivos de rechazo |
| `--map3ds-gen7-grass-summary` | `<raíz> <áreas>` | solo lectura: resumen de hierba visible y encuentros de cada área (propia, de áreas vecinas, encuentros sin hierba) |
| `--map3ds-gen7-nurse-probe` | `<copia> <área> <x> <y> <dirección>` | escribe en una copia de pruebas una enfermera: vista previa, guardado, un NPC más, demás NPC intactos, modelo cargado, script 30571, solo eventos y personajes del área, historial, restauración exacta y editor con datos antiguos; deja la enfermera para la prueba jugable |
| `--map3ds-gen7-nurse-plan` | `<raíz> <área> <x> <y> <direcciones>` | solo lectura: plantilla de la enfermera y comprobación de una casilla en varias direcciones |
| `--map3ds-gen7-nurse-restore` | `<copia> <área>` | restaura los NPC y modelos del área antes de la última enfermera, si sus originales están guardados |
| `--map3ds-gen7-area-names` | `<raíz> <áreas>` | solo lectura: nombre de cada área en el editor |
| `--map3ds-gen7-reach-audit` | `<raíz> <áreas separadas por comas o all>` | solo lectura: NPC del juego cuya zona de conversación es alcanzable a pie desde los warps (regla de paredes de la enfermera) |
| `--map3ds-gen7-visible-grass-probe` | `<copia> <área> <x> <y> <plantilla> <suelo> <fuente>` | escribe en una copia de pruebas una mancha de hierba original (bloque plantilla de una malla) centrada en una casilla: vista previa, guardado, solo cambia el bloque destino, deshacer del historial byte a byte, editor con datos antiguos; con suelo (hex) añade la zona de captura bajo la hierba (experimental si ninguna región original usa ese suelo solo) |
| `--map3ds-gen7-image-blocks` | `<copia> <imagen>` | busca en la imagen 3DS, byte a byte, el archivo de bloques (a/0/8/6) de la copia |
| `--map3ds-gen7-grass-models` | `<raíz> <bloque o -1>` | solo lectura: mallas del modelo de hierba de un bloque (o resumen de todos) con su extensión y formato |
| `--map3ds-gen7-grass-verify` | `<raíz>` | solo lectura: todos los bloques se reconstruyen byte a byte y todos los modelos de hierba se desplazan y se releen |
| `--map3ds-gen7-grass-plan` | `<raíz> <área> <x> <y> <plantilla>` | solo lectura: plantillas con texturas del área y plan de una mancha (bloque, desplazamiento, casillas, suelos y eventos debajo) |
| `--map3ds-gen7-ground-map` | `<raíz> <área> <x1> <y1> <x2> <y2>` | solo lectura: mapa de atributos de suelo de un rectángulo con NPC y warps |
| `--map3ds-gen7-catch-zone-ui-probe` | `<proyecto> <nombre>` | solo lectura: abre el proyecto en el editor de mapas y recorre el panel de zona de captura de las áreas con ese nombre (casillas disponibles, con encuentros y vista previa) |
| `--map3ds-gen7-catch-zone-rebuild` | `<copia> <imagen>` | reconstruye la imagen 3DS y busca en ella byte a byte el archivo de campo editado |
| `--map3ds-gen7-encounter-research` | `<raíz> <salida.tsv>` | investigación de solo lectura: tablas, atributos de suelo y partes de ED por área, y para cada región los triángulos que cubre |
| `--map3ds-gen7-encounter-triangles` | `<raíz> <área> <atributo>` | solo lectura: casillas con triángulos de un atributo |
| `--map3ds-gen7-encounter-verify` | `<raíz>` | solo lectura: reconstrucción byte a byte de ED y EA en todas las áreas y escritura en memoria en Pueblo Lilii |
| `--map3ds-gen7-encounter-overlap` | `<raíz> <área> <otra>` | solo lectura: matrices de las dos áreas, bloques compartidos y, por mancha de hierba de la primera, sus encuentros en la otra |
| `--map3ds-gen7-encounter-candidates` | `<raíz>` | solo lectura: manchas de hierba donde el editor permite crear una zona de captura, por área |
| `--map3ds-gen7-encounter-box-scale` | `<raíz>` | solo lectura: cobertura de cada caja de hierba leyendo su tamaño como ancho completo o como semieje |
| `--map3ds-gen7-encounter-mask-bits` | `<raíz> <área>` | solo lectura: atributos que usan las máscaras originales y suelos del terreno propio de un área |
| `--map3ds-gen7-encounter-attribute-candidates` | `<raíz> <atributos>` | solo lectura: por suelo, regiones que lo usan y manchas libres en terreno propio de cada área |
| `--map3ds-gen7-encounter-area-info` | `<raíz> <área> <atributo>` | solo lectura: matriz, eventos, regiones con las casillas que cubren y manchas libres del área |
| `--map3ds-gen7-encounter-reach` | `<raíz> <área> <atributo> <escalón>` | solo lectura: casillas de regiones y manchas libres sobre suelo conectado con los warps (indicio de que se pueden pisar) |
| `--map3ds-gen7-encounter-plan` | `<raíz> <área> <x1> <y1> <x2> <y2>` | solo lectura: casillas de hierba del rectángulo y comprobación de la zona de captura |
| `--map3ds-trainer-facing-rebuild` | `<copia> <imagen> <reextracción> <zona/área> <npc/n.º> <grados> [alcance]` | reconstruye la imagen 3DS, la reextrae y comprueba la orientación (y el alcance en Gen6). Con `-` en lugar de la carpeta de reextracción (sin espacio para una reextracción completa) solo comprueba que la imagen contiene byte a byte el archivo de campo editado |
| `--map3ds-gen6-facing-probe` | `<carpeta extraída>` | evidencia de la orientación Gen6: para cada valor 0–7, proporción de casillas de la línea de visión iguales a la del entrenador en cada dirección; solo lectura |
| `--map3ds-gen7-event-dump` | `<carpeta extraída USUM> <CSV>` | volcado de los registros de NPC (120 B) y entrenador (84 B) de todas las áreas, con sus formas y el archivo de zona del entrenador; solo lectura |
| `--map3ds-gen6-probe` | `<carpeta nueva> <carpeta extraída de X/Y u OR/AS>` | solo lectura: lee todas las zonas, matrices y bloques GR de una copia, cuenta eventos por tipo y su posición respecto a la matriz, y comprueba que los GARC de origen no cambian |
| `--nds-event-editing-probe` | `<carpeta nueva> <ROM privada Platino CPUE/1>` | edita un warp, un objeto y un activador de Hojaverde, guarda (v5), reabre, exporta, reabre la ROM exportada y restaura; escribe `MANUAL.txt` |
| `--nds-gen4-map-editor-probe` | `<carpeta nueva> <ROM privada Diamante ADAE/5>` | copia la fuente; comprueba huellas, warps, terreno, estructuras y gráficos; en Hojaverde gira un NPC, cambia el destino del warp 0, mueve un objeto de fondo y amplía un activador, y gira un entrenador de la Ruta 202; guarda, reabre, exporta, reabre la ROM exportada, restaura y compara SHA-256; escribe `MANUAL.txt` |
| `--nds-gen4-hgss-measure` | `<ROM privada HeartGold IPKE/0>` | solo lectura: mide los CRC32 de cada tabla, las tres huellas de eventos y el censo (mapas, NPC, Poké Ball, warps, entrenadores, máximos) y los compara con el perfil |
| `--nds-gen4-hgss-probe` | `<carpeta nueva> <ROM privada HeartGold IPKE/0>` | mide como la anterior; abre terreno, estructuras y gráficos; en Pueblo Primavera cambia el destino de la puerta de la casa del suroeste y amplía el activador de la salida oeste; gira un NPC «mirar fijo» de la Ruta 29; en la Ruta 30 mueve un objeto oculto y gira un entrenador; comprueba que una Poké Ball no se mueve y que no se crean NPC; guarda, reabre, exporta, reabre la ROM exportada, compara ARM9 y el resto de archivos, restaura y compara SHA-256; escribe `MANUAL.txt` |
| `--nds-gen5-black-probe` | `<carpeta nueva> <ROM privada Negro IRBO/0>` | perfil y censo; terreno y gráficos; en Pueblo Arcilla una puerta de casa vecina lleva a la otra; en la Ruta 1 gira un NPC y un entrenador «mirar fijo» y mueve un objeto oculto; comprueba que una Poké Ball no se mueve y que no se crean NPC; amplía y restaura un activador; guarda, reabre, exporta, reabre la ROM exportada, compara ARM9 y el resto de archivos, restaura y compara SHA-256; escribe `MANUAL.txt` |
| `--nds-gen5-black-view-probe` | `<carpeta nueva> <ROM privada Negro IRBO/0>` | abre el editor real fuera de pantalla con la copia (terreno y capa gráfica), selecciona un entrenador de la Ruta 1, previsualiza su giro sin guardar y escribe una captura PNG |
| `--nds-gen5-white-probe` | `<carpeta nueva> <ROM privada Blanco IRAS/0> <ROM privada Negro IRBO/0>` | compara las tablas de mapa con Negro (idénticas) y los scripts (propios); censo, terreno y gráficos; en Pueblo Arcilla la casa vecina de la derecha lleva a la de la izquierda; gira un entrenador de la Ruta 1 y un NPC de Pueblo Terracota; mueve un objeto oculto de la Ruta 3; rechaza Poké Ball y NPC nuevos; amplía y restaura un activador; guarda, reabre, exporta, reabre, compara ARM9 y archivos, restaura con SHA-256 idéntico; escribe `MANUAL.txt` |
| `--nds-gen5-buildings-probe` | `<carpeta nueva> <ROM privada Negro IRBO/0, Blanco IRAS/0 o Blanco 2 IRDO/0>` | solo lectura, sin copiar la ROM (SHA-256 comparado antes y después): censo de edificios de todos los bloques de mapa, avisos, triángulos sin textura, casillas bloqueadas bajo los edificios frente al total, warps que tocan un edificio, cachés acotadas; PNG comparativos sin/con edificios, con eventos y con las cuatro estaciones (privados) |
| `--nds-gen5-white2-probe` | `<carpeta nueva> <ROM privada Blanco 2 IRDO/0>` | censo y apertura de las 615 matrices; terreno y gráficos; en Ciudad Engobe una casa lleva a otra y un NPC sin movimiento mira arriba; en la Ruta 20 gira un entrenador y mueve un objeto oculto; edita y restaura un activador y un NPC del mapa 593; rechaza Poké Ball y NPC nuevos; guarda, reabre, exporta, reabre, compara ARM9 y archivos, restaura con SHA-256 idéntico; escribe `MANUAL.txt` |
| `--nds-map-render-probe` | `<carpeta nueva> <ROM privada Platino CPUE/1>` | solo lectura: decodifica todas las texturas de mapa y de edificios, lee los 666 modelos de terreno y los 590 de edificios, comprueba los materiales de Hojaverde y guarda un atlas y el render cenital del bloque (privados) |
| `--nds-trainer-vision-probe` | `<carpeta nueva> <ROM privada Platino CPUE/1>` | copia la fuente; comprueba las huellas y el censo de entrenadores; gira un entrenador «mirar fijo» de la Ruta 202 y amplía su visión, guarda (checkpoint v4), reabre, exporta, reabre la ROM exportada en el editor, restaura y compara SHA-256; escribe `MANUAL.txt` |
| `--nds-gen5-items-probe` | 2 o más |  |
| `--nds-gen5-random-probe` | 2 o más |  |
| `--nds-gen5-starters-probe` | 2 o más |  |
| `--nds-gen5-w2-probe` | exactamente 2 |  |
| `--mod-audit-apply` | ROM DS o copia 3DS, salida nueva, plan JSON y semilla |  |
| `--mod-audit-options` | ROM DS o copia 3DS, salida nueva, secciones y opciones fijadas |  |
| `--bdsp-only` | — | sí |
| `--bdsp-ui-only` | — | sí |
| `--swsh-trainer-bag-real` | Extracción de Espada o Escudo, o una carpeta con su `exefs/main` (solo lectura): el parche que oculta la mochila contra entrenadores, su exportación junto a los demás, receta, perfil, deshacer y ventana de entrenadores |  |
| `--swsh-stages-real` | Extracción de Espada o Escudo (solo lectura): evoluciones a su nivel, fase intermedia, un reemplazo por zona y combates dobles por grupo; comprueba las tablas de salvajes de las dos versiones |  |
| `--trainer-stages-real` | Extracción 3DS (solo lectura): evoluciones a su nivel, fase intermedia y combates dobles por grupo en los entrenadores |  |
| `--pre-evolution-moves-real` | ROM de DS o extracción de 3DS, Espada/Escudo o BDSP (solo lectura): los evolucionados reciben al nivel 1 los movimientos de sus preevoluciones, sin pasar del tope del juego ni cambiar su propia lista; con sus niveles, quedan solo para el recordador y el programa se cambia para leerlos |  |
| `--wild-areas-real` | Extracción 3DS (solo lectura): un reemplazo por mapa o lugar y evoluciones a su nivel en los salvajes |  |
| `--bdsp-probe` | Extracción 1.3.0 de Diamante Brillante o Perla Reluciente, carpeta nueva y parte (`cells`, `extras`, `digging`, `items`, `options`, `teams`, `mod`, `profiles`, `analysis`, `chart` o `maps`; son independientes) |  |
| `--mechanics3ds-real` | Extracción 3DS, carpeta nueva y partes (`persistent`, `candy`, `caps`, `relearner`, `purchase`, `mints`, `badges`, `tweaks`, `tweaks-mix`, `secret`, `teams`, `teams-mix`): instala cada mecánica en una copia de los archivos que usa, la vuelve a leer, repite el perfil, convive con las demás y se deshace. `MECHANICS_KEEP` conserva el código parcheado para emularlo |  |
| `--nds-own-code-real` | Carpeta nueva y ROM DS (solo lectura): mecánicas con código propio de la cuarta y la quinta generación, varios equipos, exportación y repetición del perfil. Deja en la carpeta los bloques de código para emularlos |  |
| `--parity-options-real` | Extracción 3DS o de Espada/Escudo, o ROM DS (solo lectura), y parte opcional (`badges`, `taught`, `facilities`, `templates`, `studio` o `guided`): opciones comunes a todas las generaciones |  |
| `--text-bank-real` | ROM DS o extracción de Espada/Escudo o BDSP (solo lectura): el editor de textos lee y escribe cada banco sin cambiar los demás |  |
| `--swsh-maps-real` | Extracción de Espada o Escudo y carpeta nueva: lectura y edición de mapas |  |
| `--bdsp-ui-probe` | La misma extracción y carpeta nueva |  |
| `--nds-sister-only` | — | sí |
| `--nds-stack-probe` | ROM DS limpia y perfil oficial (`OF-xx`): tras cada operación, ninguna tabla vuelve a la original |  |
| `--codec-only` | — | sí |
| `--performance-probe` | Extracción 3DS y, opcional, editores: tiempos, memoria y SHA-256 de cada propuesta con semilla fija. `Window` mide cada sección en la ventana real. Solo lectura |  |
| `--engine-package-compare` | Extracción 3DS, dos paquetes descomprimidos, carpeta nueva y receta (archivo, `native` o `relearner`): el motor original de ambos, con la misma semilla, debe dejar archivos idénticos |  |
| `--nds-sister-probe` | Carpeta nueva y ROM de Perla, SoulSilver o Negro 2 |  |
| `--nds-boundless-only` | — | sí |
| `--nds-boundless-real` | ROM de Boundless Black 2 y carpeta nueva |  |
| `--nds-boundless-batch` | ROM de Boundless Black 2 y carpeta nueva |  |
| `--nds-boundless-officials` | ROM de Boundless Black 2, carpeta nueva y claves separadas por comas |  |
| `--nds-matrix-single` | ROM y salida `.nds` |  |
| `--usum-expansion-only` | — | sí |
| `--usum-expansion-real` | copia con la Expansion y salida A de `--seed-matrix-single` |  |
| `--usum-expansion-profile` | copia con la Expansion, extracción original y salida nueva |  |
| `--usum-expansion-official` | copia con la Expansion, carpeta nueva y claves separadas por comas |  |
| `--usum-expansion-patches` | extracción USUM, salida nueva y parte opcional (`solo` o `juntos`) |  |
| `--nds-romhack-probe` | 2 o más |  |
| `--nds-roundtrip-probe` | 2 o más |  |
| `--nds-ui-probe` | exactamente 2 |  |
| `--pokefeur-probe` | exactamente 3 |  |
| `--read-facilities` | 1 o más |  |
| `--story-probe` | 1 o más |  |
| `--xy-curve-probe` | 1 o más | Curva de entrenadores X/Y en memoria con cuatro configuraciones de Trainer Level Caps: ventanas entre jefes, suelos auditados, mínimo 5, postgame intacto y casos conocidos. Fija la versión 1 del escalado por cronología. No escribe. |
| `--xy-scaling-report` | `<salida>` + 1 o más extracciones X/Y | Escalado de entrenadores X/Y versión 2 en memoria con cinco configuraciones de caps (incluidas iguales y decrecientes): ventanas, suelos de miembros, orden de la historia, jefes, postgame, mínimo 5, casos conocidos, versión por defecto y reproducción de plantillas sin versión, y mismos niveles en un proyecto ya randomizado. Escribe en `<salida>` un CSV por extracción y configuración (original, versión 1, versión 2 y versión 2 sin mínimo) para `tools/story-chronology/xy_report.py`. No escribe en las fuentes. |
| `--xy-scaling-persistence-probe` | exactamente 1 | En memoria sobre una extracción X/Y: una plantilla capturada con curva 2,40, separación 3 y versión 2 se restaura en otra sesión y reproduce los mismos niveles (distintos de 1,60); una plantilla sin curva ni versión reproduce 1,60 y la versión 1; con caps por debajo de 5 los jefes conservan su cap y los demás entrenadores quedan por debajo de su jefe. No escribe en la fuente. |
| `--xy-recipe-probe` | exactamente 5 | `<salida> <extracciones> <proyecto> <receta.json> <cantidad>`: Batch real de X/Y (rebuild) y reextracción de cada ROM; comprueba contrato, Player Level Caps sincronizado, mentas, iconos, Persistent Items, recordador, clases originales y curva. Salidas nuevas; el proyecto solo se lee. |
| `--xy-rom-check` | exactamente 4 | `<rom.3ds> <extracción nueva> <proyecto> <receta.json>`: reextrae una ROM del Batch y aplica las mismas comprobaciones que `--xy-recipe-probe`. |
| `--trainer-dump` | exactamente 2 |  |
| `--place-names` | <ROM DS o extracción de Espada/Escudo o BDSP> | Nombres de lugar de salvajes, objetos del mapa y tiendas; `PLACE_NAMES_ALL=1` los muestra todos. Solo lee |
| `--xy-integration-probe` | 2 o más | `inspect` o `preview` sobre un proyecto X/Y, u `order`/`apply` con pasos `caps`, `caps-update`, `caps-remove`, `mints`, `icons`, `pi`, `mega`, `mega-remove`: `order` aplica, deshace en orden inverso y compara todos los bytes; `apply` conserva el resultado. Solo copias aisladas. |
| `--template-load-probe` | exactamente 3 |  |
| `--read-field6` | 1 o más |  |
| `--read-hm6` | 1 o más |  |
| `--read-machine7-recipes` | 1 o más |  |
| `--read-only-roms` | 1 o más |  |
| `--read-static-profiles` | 1 o más |  |
| `--read-text-classification` | 1 o más |  |
| `--read-title-movies` | 1 o más |  |
| `--read-titles6` | 1 o más |  |
| `--read-tm6-compatibility` | 1 o más |  |
| `--relearner-real` | exactamente 3 |  |
| `--requested-real` | 1 o más |  |
| `--review73-real` | 1 o más |  |
| `--single-purchase-backend` | exactamente 1 |  |
| `--single-purchase-copies` | exactamente 2 |  |
| `--sword-surprise-audit` | exactamente 1 |  |
| `--sword-surprise-probe` | exactamente 2 |  |
| `--swsh-divine-probe` | exactamente 1 |  |
| `--swsh-expansion-probe` | exactamente 2 |  |
| `--swsh-gameplay-probe` | exactamente 2 |  |
| `--swsh-e2e-real` | exactamente 2 | Extracción (solo lectura) y carpeta vacía. Aplica todos los motores con las opciones de paridad, lo exporta como perfil V2, genera un Batch de 2 ROMs y analiza los archivos (solo archivos del juego, sin ExeFS, sin Gigamax ni Dinamax, plantilla de evoluciones, Progressive Move Power, recompensas de incursión sin caramelos y Aventuras Dinamax exportadas); reproducir la receta registrada da los mismos bytes. Unos 80 s por juego. |
| `--official-author` | `<catálogo> <salida nueva>` | Sin juegos. Genera los documentos de Espada/Escudo y de DS del catálogo oficial y el manifiesto, y copia byte a byte los de 3DS. |
| `--nds-official-batch` | `<ROM DS limpia> <carpeta> <OF-xx> <nombre> <cantidad> <maestra> [complementos…]` | ROM limpia (solo lectura). Genera un lote con un perfil oficial de DS para probarlo en el juego. |
| `--nds-official-real` | `<ROM DS limpia> <salida nueva> [OF-xx,…]` | ROM limpia (solo lectura) y carpeta vacía. Aplica en memoria cada perfil oficial del juego, solo y con sus complementos: misma semilla y mismas tablas, movimientos propios, curva de BST, niveles de jefes y nadie por encima del siguiente jefe. Con OF-03 genera además un lote de dos ROM, las vuelve a leer y las borra. |
| `--swsh-official-real` | `<extracción> <salida nueva> [OF-xx,…]` | Extracción (solo lectura) y carpeta vacía. Aplica cada perfil oficial SWSH, solo y con sus complementos (en Escudo, solo todos juntos), exporta y analiza los mods: determinismo, archivos previstos, especies, BST, niveles, potencia, movimientos propios, límites de nivel y parches. Entre 1 y 5 min por perfil. |
| `--swsh-rom-analysis-real` | `<limpia> <carpeta del mod> <salida nueva> [fiel\|estructura]` | Extracción limpia de Espada/Escudo y un mod (solo lectura). Crea los dos perfiles, los aplica en memoria y compara cada tabla con el mod. Alrededor de 1 min la copia fiel y 3 min la estructura. |
| `--rom-analysis-real` | `<limpia> <ROM extraída> <salida nueva> [fiel\|estructura\|panel]` | Dos extracciones de 3DS (solo lectura) y una carpeta vacía. Crea el perfil fiel y el de estructura, los aplica a copias y compara el resultado con la ROM; `panel` dibuja la pantalla. Las mitades son independientes: alrededor de 1 min cada una. |
| `--nds-rom-analysis-real` | `<ROM DS limpia> <ROM DS> <salida nueva>` | Dos ROM de DS (solo lectura). Crea el perfil fiel y los de estructura, los aplica en memoria, compara cada tabla con la ROM y vuelve a abrir la exportada. Alrededor de 1 min. La salida contiene una ROM: no compartir. |
| `--nds-upr-probe` | `<salida nueva> <ROM DS limpia>…` | ROM limpias (solo lectura). Aplica en memoria cada opción al estilo de Universal Randomizer, comprueba su efecto, exporta y vuelve a leer. Menos de 1 min por ROM. |
| `--nds-romhack-survey` | `<ROM DS limpia> <romhack>` | Qué leen los editores de DS en un romhack y cuánto cambia cada sección. Solo lee. |
| `--rom-extraction-real` | `<ROM descifrada> <carpeta nueva>` | Extrae una ROM real con el servicio de la aplicación; la ROM solo se lee. |
| `--swsh-legacy-engines` | exactamente 2 | Extracción y archivo de salida. Una huella SHA-256 por motor con opciones anteriores a la paridad; compilado también desde `main`, las dos salidas deben coincidir salvo el `placement.gfpak` de los modelos de los iniciales. |
| `--swsh-global-probe` | exactamente 2 |  |
| `--swsh-parity-probe` | exactamente 1 |  |
| `--swsh-polish-probe` | exactamente 1 |  |
| `--swsh-probe-mod` | exactamente 2 |  |
| `--swsh-random-probe` | exactamente 3 |  |
| `--swsh-read-only` | exactamente 1 |  |
| `--swsh-table-probe` | exactamente 1 |  |
| `--swsh-version-probe` | exactamente 2 |  |
| `--swsh-visual-preview` | exactamente 2 |  |
| `--template-feedback-copies` | 1 o más |  |
| `--template-studio-shops-copies` | 1 o más |  |
| `--verify-existing-rebuild` | exactamente 3 |  |

## Suites incluidas en el CI

Eventos DS fase 1: `--nds-events-only` ejecuta los casos sintéticos de mapas, archivos de eventos, límites, scripts, preservación de bytes y checkpoints inmutables. Sus casos se incluyen en `--nds-only`. `--nds-events-ui-only` comprueba la vista WPF fuera de pantalla y escribe capturas de fixtures en `bin/.../nds-events-ui/`; no acredita interacción real ni juego. El CI ejecuta ambas rutas mediante `--nds-only` y `--nds-events-ui-only`.

`--nds-events-probe <salida nueva> <ROM privada Platino CPUE/1>` copia la fuente a la carpeta nueva y verifica guardado/checkpoint, reapertura, reconstrucción, restauración y bytes ajenos. Prepara `MANUAL.txt` y una ROM aislada de prueba. No ejecuta un emulador ni acredita jugabilidad. No pasar una ROM de trabajo o guardado como salida; la carpeta debe ser nueva.

`.github/workflows/3ds-progressive-ci.yml` ejecuta las opciones marcadas "sí" y después `--synthetic-only`. Las comprobaciones con datos reales no pueden correr en CI porque no hay ROMs disponibles.

### Mentas fase 2

`--usum-mints-distribution-only`: pools opcionales, tiendas y BP, EI/EB, Pickup, dependencias, recetas Global/Batch, determinismo y deshacer sobre fixtures sintéticos US/UM. No acredita validación jugable.

`--usum-mints-distribution-real-copies <salida nueva> <Ultra Sol fase 1.1> <Ultra Luna fase 1.1>`: copia ambos proyectos privados, ejecuta la receta combinada con el motor Global/Batch real y verifica reapertura y conservación de BP, precios e iconos. No reconstruye ROM ni acredita juego en emulador.

Matrices DS, fase visual 1: `--nds-map-layout-only` valida secciones opcionales, propiedad de celdas, coordenadas de 32×32, límites y lectura inmutable. `--nds-map-layout-probe <informe JSON nuevo> <ROM privada Platino CPUE/1>` exige el perfil acreditado, lee las 289 matrices y 593 contextos de cabecera, comprueba el NPC 0 de T01 y compara el SHA-256 de la fuente y todos los bytes del archivo de eventos antes/después. El directorio padre del informe debe existir; el archivo debe ser nuevo. No crea sesiones, checkpoints ni ROMs. Véase [NDS_MAP_LAYOUT_PHASE1.md](NDS_MAP_LAYOUT_PHASE1.md).

Lienzo DS de solo lectura, fase visual 2: `--nds-map-canvas-only` valida el modelo espacial (conversión tile/píxel, zoom, desplazamiento, ajuste, hit-test, selección, celdas explícitas/contextuales/ajenas y eventos fuera de la máscara o de la matriz). `--nds-map-canvas-ui-only` abre la vista Eventos con una ROM sintética tipo 411 (matriz 30×30, una celda explícita), comprueba sincronización tabla↔lienzo, cambio de mapa, modos, capas, accesibilidad, tiempo de dibujo, ausencia de cambios en la sesión y la fuente, y que previsualizar/guardar siguen funcionando; guarda capturas en `nds-map-canvas/` junto al ejecutable. Ninguna sustituye una prueba en el juego. Véase [NDS_MAP_CANVAS_PHASE2.md](NDS_MAP_CANVAS_PHASE2.md).

Terreno DS, fase visual 3: `--nds-map-terrain-only` valida el lector de `land_data` (orden fila-mayor z×32+x, solo el bit 15 como colisión, validación estricta de cabeceras y longitudes, celdas vacías o fuera de tabla = desconocido, perfil CPUE/1 con CRC32), la consulta espacial (Permitido / Bloqueado / Indeterminado con procedencia y límites), matrices compartidas entre cabeceras, el caso 411 y el rendimiento. `--nds-map-terrain-ui-only` abre la vista con y sin datos de terreno, comprueba la capa, la leyenda, el inspector, el dibujo con la capa activada y desactivada, el tiempo de dibujo de 960×960 y que previsualizar y guardar siguen funcionando; guarda capturas en `nds-map-canvas/`. `--nds-map-terrain-probe <informe JSON nuevo> <ROM privada Platino CPUE/1>` exige el perfil, lee los 666 miembros de `land_data`, comprueba el caso 411 y la alineación con los eventos reales y el SHA-256 de la fuente antes y después. No crea sesiones, checkpoints ni ROMs. Véase [NDS_MAP_TERRAIN_PHASE3.md](NDS_MAP_TERRAIN_PHASE3.md).

Mover NPC DS, fase visual 4: `--nds-npc-drag-only` valida la política de bloqueo/advertencia (colisión, límites del editor, casilla ocupada, otra cabecera, rango de activador, sin datos), la conversión píxel→tile con distintos zoom y desplazamientos y que el arrastre no muta eventos. `--nds-npc-drag-ui-only` abre la vista con una ROM sintética tipo 411 y comprueba herramienta Seleccionar/Mover NPC, arrastre, fantasma, cancelación (Esc, herramienta, mapa, modo), propuesta antes/después, aceptación mediante la previsualización existente, checkpoint con la posición arrastrada, restauración de los bytes originales, archivos de eventos compartidos y que durante el arrastre no hay escrituras. Guarda capturas en `nds-map-canvas/`. No sustituye la prueba en el juego. Véase [NDS_NPC_DRAG_PHASE4.md](NDS_NPC_DRAG_PHASE4.md).

NPC estructurales DS, fase 5A: `--nds-npc-structure-only` valida la construcción del registro de 32 bytes, las reglas (ID libre, gráfico y movimiento acreditados, límites, tope de 51), la reconstrucción del NARC con todos los demás miembros idénticos, el checkpoint versión 2 (y que la versión 1 no cambia), documentos inválidos, propuestas obsoletas, fallos de escritura, concurrencia, exportación con `NdsRom.Save` y la política de pegar/cortar/eliminar. `--nds-npc-structure-ui-only` abre la vista con una ROM sintética tipo 411 y recorre botones, colocación, formulario, propuesta, guardado y restauración, pegar/cortar, rechazo de eliminar, cancelaciones y archivo compartido; guarda capturas en `nds-map-canvas/`. `--nds-npc-structure-probe <carpeta nueva> <ROM privada Platino CPUE/1>` hace el recorrido real añadir → checkpoint v2 → exportar → reabrir → restaurar sobre una copia, compara cada archivo ajeno y el SHA-256 de la fuente. No sustituye la prueba en el juego. Véase [NDS_NPC_STRUCTURAL_PHASE5A.md](NDS_NPC_STRUCTURAL_PHASE5A.md).

NPC con comportamiento: `--nds-npc-script-only` valida la lectura de la tabla de scripts (0xFD13), el reconocimiento exacto de la enfermera y de los mensajes simples, la ampliación de un archivo de scripts sin alterar los demás, el checkpoint versión 3, la exportación de eventos y scripts, la combinación con scripts de otros módulos y el rechazo de operaciones no acreditadas. `--nds-npc-script-ui-only` recorre en la vista el pegado de la enfermera en otro mapa (comportamiento preseleccionado y dependencias), la duplicación de un NPC de mensaje (script compartido) y la restauración. `--nds-npc-script-probe <carpeta nueva> <ROM privada>` hace el recorrido real con la enfermera de Jubileo en Pueblo Hojaverde y con «Añadir enfermera» en la Ruta 201 ([NDS_ANADIR_ENFERMERA_A1.md](NDS_ANADIR_ENFERMERA_A1.md)). No sustituye la prueba en el juego. Véase [NDS_NPC_SCRIPTS_PHASE6.md](NDS_NPC_SCRIPTS_PHASE6.md).

Corrección de NPC estructurales: `--nds-live-ui-probe <ROM privada> <carpeta nueva> <ancho> <alto>` reproduce con entrada real de Windows el flujo del propietario (buscar T01, duplicar con fantasma, menú contextual «Pegar aquí», copiar desde otro mapa, eliminar un NPC añadido con Supr, exportar y restaurarlo todo) sobre una copia de la ROM, guarda capturas y un registro en la carpeta nueva y comprueba que la fuente no cambia. Es una prueba de diagnóstico local; las comprobaciones automáticas siguen siendo `--nds-npc-structure-only` y `--nds-npc-structure-ui-only`.

Estructuras DS, fase 5B: `--nds-map-props-only` valida el lector de la sección de *map props* de `land_data` (48 bytes por entrada, coma fija 20.12, origen en el centro del bloque), la entrada parcial que el motor ignora, la validación estricta de archivos, el perfil CPUE/1, la colocación en una matriz (celdas vacías, bloques compartidos, cabeceras) y la capa del modelo. `--nds-map-props-ui-only` comprueba la capa «Estructuras» (y que «Modelos/texturas» figura como no disponible), la selección con procedencia y límites, que al seleccionar una estructura el evento deja de estar seleccionado y Copiar/Cortar/Duplicar/Eliminar no pueden actuar sobre él, la prioridad de los eventos, la ausencia de datos y el rendimiento. `--nds-map-props-probe <informe JSON nuevo> <ROM privada Platino CPUE/1>` analiza los 666 miembros reales, contrasta el origen y los ejes con la colisión y comprueba el caso 411; compara el SHA-256 de la fuente. `--nds-map-props-ui-probe <carpeta nueva> <ROM privada Platino CPUE/1>` abre el editor de eventos real, fuera de pantalla, sobre una copia en esa carpeta: capa en 411 · T01, clic en una estructura del bloque (3,27), operaciones de NPC desactivadas, Supr sin efecto, capturas a 1280, 1100 y 760 y SHA-256 de la fuente y de la copia sin cambios. No lee modelos NSBMD ni texturas. Véase [NDS_MAP_PROPS_PHASE5B.md](NDS_MAP_PROPS_PHASE5B.md).

## MT de campo SWSH

- `--swsh-field-tms-only`: suite focalizada sintética del motor MT, protección, semillas e integración con overlay, Global y Batch. No usa juegos ni valida jugabilidad.
- `--swsh-evolutions-only` (SWSH-003): suite sintética de las evoluciones de Espada/Escudo. Comprueba que el editor muestra exactamente las opciones del editor 3DS y que los motores siguen sus reglas: tolerancia de BST y nivel de intercambio de los ajustes personalizados; filtros del randomizador original (legendarios, míticos, crecimiento, tipo, ventana de BST); «evolucionar en cada nivel»; conversión original de intercambios. No usa juegos ni valida jugabilidad. Evoluciones difíciles (C11): la amistad pasa a nivel conservando día y noche, los métodos especiales pasan a nivel, se conserva el nivel propio, no cambian torres, objetos ni destinos y solo se aplican con su opción.
- `--swsh-data-real <extracción> [runtime|events|machines|economy|personal|trainers|teams|forms]` (sin parte, todas; `SWSH_TWEAKS_KEEP` conserva el ejecutable parcheado): comprobación real de solo lectura sobre una extracción de Espada o Escudo. Iniciales: al cambiar los regalos iniciales, los tres modelos de la escena de elección de Postwick (`a_0101.bin` de `placement.gfpak`) los siguen; el resto del paquete no cambia, volver a los originales deja la escena idéntica y compone con las MT de campo. Eventos: estáticos, regalos e intercambios con las opciones 3DS (generaciones, legendarios y míticos, tolerancia de BST, legendario por legendario, bloqueo de legendarios en regalos, iniciales básicos, escalado de niveles) y regalos DLC protegidos. MT: TM Sanity, Follow Evolutions y sus equivalentes de tutores solo añaden compatibilidad y solo tocan esos bits. Tiendas: objetos X conservados, Cápsula Habilidad prohibida, solo tiendas especiales. Objetos: multiplicador de precios redondeado a 10. Entrenadores con las opciones 3DS: IV al máximo, habilidades 1/2/oculta, IA máxima, sin Furia Dragón ni Bomba Sónica, shinies cerca del 3 %, 6 Pokémon solo para importantes (3 en combates múltiples), evolución final forzada, filtros de generación y legendarios, un tipo por entrenador, clases aleatorias seguras (especiales conservadas), recetas antiguas sin cambios y determinismo. Salvajes: filtros de generación y legendarios de 3DS; sin ellos (recetas antiguas) entran todas las especies. Movimientos huevo (`tamagowaza`): lectura real, formas por su tabla, ampliación a 18 movimientos únicos y utilizables (sin Forcejeo, Furia Dimensional, Brecha Siniestra ni movimientos Dinamax), cuota STAB, sin ampliar conserva el número, alcance, determinismo y edición manual en el sitio. Pokémon: variación de estadísticas por casilla (±%, Shedinja intacto), probabilidad de un solo tipo y de repetir grupo huevo, recetas antiguas con los sorteos anteriores y un solo cambio por estadística variada y barajada. Formas (P08): solo se colocan formas presentes en el juego, nunca formas de combate (Zen, Corona, Eternamax, núcleos de Minior), las regionales y las fusiones solo con su opción, se sortean en entrenadores, salvajes y eventos, los iniciales siguen en la forma 0 y las recetas antiguas no cambian. Progressive Move Power de entrenadores: lee los datos de movimientos, todos los movimientos quedan en la fila de su nivel final (también los naturales de los Pokémon sin movimientos) y sin la opción no cambia ningún movimiento. Incursiones Dinamax (W08): mismas tablas y entradas, especies presentes y seguras sin legendarios salvo con su opción, habilidad 1/2/oculta, sin Gigamax, solo cambia `nest_hole_encount.bin` del paquete y las recetas anteriores no tocan las incursiones. Recompensas de incursión: mismas tablas, las DT siguen siendo DT y el resto son objetos permitidos, solo cambian las dos tablas de recompensas, la opción sin caramelos solo sustituye caramelos (y los excluye al randomizar) y las recetas anteriores no las tocan. Niveles de salvajes en %: solo cambian los bytes de nivel de las dos tablas, escalados y limitados a 1–100, y el resto del paquete no cambia. Quitar el afecto: función de amistad en combate con sus bytes originales y sus diez llamadas, IPS que solo cambia esas dos instrucciones, Build ID distinto rechazado, exportación Ryujinx y Atmosphère solo con el IPS, acción de receta y Profile V2, reproducción, restauración, deshacer y casilla del editor de entrenadores (se exporta a una carpeta temporal). Intercambios con cualquier Pokémon: instrucciones del filtro, IPS que solo invierte el orden de sus dos ramas, Build ID distinto rechazado, 23 registros con especie 0 y forma 255 sin otros cambios, exportación del archivo y del IPS en los dos formatos, un único IPS con el afecto, acción de receta y Profile V2, reproducción, restauración, deshacer, composición en cualquier orden con la aleatorización de intercambios y casilla del editor. Naturalezas y EV de entrenadores: sin la opción no cambian; con ella, naturalezas 0–24 variadas y EV de 508 en total, múltiplos de 4 y como mucho 252. Aventuras Dinamax: los legendarios no cambian, el resto son especies presentes y seguras sin legendarios ni Gigamax, con los cuatro últimos movimientos por nivel (las filas con menos de cuatro movimientos se quedan igual), solo cambia su tabla y las recetas anteriores no la tocan. Template de evoluciones de Gen8: añade rutas sin quitar las originales (Kadabra por nivel 37 además de intercambio, objetos de intercambio como objeto equipado de día y de noche, Mime Jr. a Mr. Mime de Galar), omite las especies que no están, no cambia nada al aplicarlo dos veces y solo escribe tablas de evolución. Entrenadores: «Quitar Gigamax» deja el Dinamax y «Quitar Dinamax» quita los dos; por defecto se conservan. Eventos (P09): Zacian, Zamazenta y Eternatus de la historia solo se conservan con la opción nueva. No valida jugabilidad.
- `--nds-upr-only`: opciones al estilo de Universal Randomizer en Gen4 y Gen5 con juegos sintéticos: reglas, determinismo y recetas antiguas sin cambios.
- `--nds-official-only`: perfiles oficiales de DS y Batch por perfil. Comprueba que los 60 documentos del catálogo son los que genera la autoría y que cada combinación de complementos es una receta; con un juego sintético, que la misma semilla repite todo el lote, el informe y las páginas «Perfiles» y Batch.
- `--nds-rom-analysis-only`: análisis de ROM de DS y perfiles `nds.*` con juegos sintéticos de Gen4 y Gen5: archivos con el tamaño mal escrito, valores movidos en scripts, solo lectura, perfil fiel y ROM exportada, campos rechazados, historial, estructura con la misma semilla y pantalla.
- `--swsh-rom-analysis-only`: análisis de un mod de Espada/Escudo con tablas sintéticas: carpetas, solo lectura, perfil fiel byte a byte, registros enteros rechazados, configuración del módulo, estructura y pantalla.
- `--swsh-profiles-only`: suite sintética de Profile V2 en Espada/Escudo (SWSH-009). Cubre la conversión de una receta SwitchGlobal v1 en un perfil `switch`/`SWSH` válido, sin semillas grabadas; que la misma semilla maestra dé el mismo mod en dos proyectos limpios y otra maestra uno distinto; las semillas derivadas por operación; que una maestra fija ignore la de la ejecución; el rechazo de un perfil de Espada en Escudo; el Batch por perfil (cada mod sigue la semilla de su ROM y la misma maestra repite los mods); que los tipos `nx.*` sean exclusivos de Switch; y deshacer/rehacer por operación (cada operación es un paso, se guardan las 10 últimas, una operación nueva anula el rehacer, una vista previa de otro estado se rechaza y las sesiones aisladas no guardan pasos). En `--swsh-ui-only`, la página Global Template muestra las acciones de perfil y el Batch no cambia. No usa juegos ni valida jugabilidad.
- `--swsh-editors-only`: suite sintética de paridad de los editores de Espada/Escudo con sus equivalentes 3DS: movimientos (tipos, categoría física/especial conservando los de estado, Forcejeo y Maldición protegidos, Modo Metrónomo), estáticos/regalos/intercambios (grupos y opciones 3DS, importación de templates antiguos) MT (tarjetas de compatibilidad) entrenadores (grupos, etiquetas y valores por defecto 3DS; la receta conserva las opciones) salvajes (especies permitidas de 3DS) y movimientos huevo (opciones originales de 3DS y alcance). No usa juegos ni valida jugabilidad.
- `--swsh-field-tms-probe <extracción> <salida nueva>`: inventario MT real por edición, preview determinista, diff de todos los miembros, exportación aislada y conservación del origen. No instala mods ni ejecuta el juego; no acredita DLC. La salida contiene datos extraídos: mantener fuera del repositorio.
