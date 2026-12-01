# Pokémon X/Y — integración de Player Level Caps, mentas, Persistent Items y curva de entrenadores

Esta entrega reúne en una sola rama el trabajo de mentas (#147), Player Level Caps (#149) y el prototipo local de Player Level Caps, y lo convierte en funciones generales de la aplicación para Pokémon X y Pokémon Y, originales o randomizados.

## 1. Player Level Caps X/Y

### Comportamiento

- La tabla tiene diez caps: el de cada «siguiente jefe» (Violeta, Lino, Corelia, Amaro, Lem, Valeria, Ástrid, Édel, Alto Mando, Dianta). El índice es el número de medallas: con 0 medallas rige el cap de Violeta.
- Con 8 medallas rige el cap del Alto Mando; al completar los cuatro combates del Alto Mando y en la sala posterior a Dianta rige el de Dianta; con la bandera del Salón de la Fama el máximo es 100.
- Limita la experiencia (también Repartir Experiencia y subidas de varios niveles) y bloquea el Caramelo Raro sin consumirlo. Un Pokémon que ya supera el cap no baja de nivel.
- El payload ARM es el aceptado en juego (`native/3ds/player-level-caps-xy`), sin cambios: tres hooks en `code.bin`, la instrucción de límite del Caramelo Raro, un puente de 20 bytes en `DllBattle.cro` y el tamaño de código del ExHeader.

### Admisión general (sin huellas de una semilla)

`GameXYPlayerCapsService` usa el contrato común de composición X/Y (`Gen6MintRuntimeDependencies.Capture`):

| Comprobación | Qué se acredita |
|---|---|
| Identidad | Title ID de X o Y en NCCH y ExHeader; forma del ExHeader (bit BLZ y tamaño de código de los caps normalizados). |
| Ejecutable | Complemento de `code.bin` fuera de los rangos tipados que editan los randomizers (MT/MO, Pickup, MO, tiendas y su vector de 26 punteros, intercambios, iconos de mentas), con Player Level Caps y los umbrales de amistad normalizados a sus palabras originales. |
| Relocaciones | `static.crs` exacto. |
| CRO | Inventario completo; `DllBattle`, `DllField` y `DllPoke3Select` por forma acreditada (tabla de tipos, Escudo Real, las dos puertas de Persistent Items, encuentros estáticos, regalos, iniciales); `DllBag` original o con mentas; el resto exacto. |
| CRR | Entradas normalizadas al inventario original; firma y metadatos sin cambios. |
| Datos | Ranuras de mentas en objetos, textos e imágenes; registro del Caramelo Raro (ID 50) idéntico salvo el precio. |
| Estado de los caps | Todo o nada en los tres recursos: una mezcla es una instalación parcial y se rechaza. |

Se rechazan instrucciones desconocidas, archivos de otro título, arenas ocupadas por otros datos, instalaciones parciales y propuestas obsoletas. Los hashes CRO desactualizados por otros editores se reparan y el CRR se reconstruye con el inventario completo dentro de la misma transacción reversible.

### Ediciones tipadas acreditadas

- **Umbral de evolución por amistad.** En el `code.bin` original, la rutina de evolución (VA `0x49F414`) salta por su tabla (archivo `0x39F460`) a `0x39F4EC`, `0x39F4F8` y `0x39F510` para los métodos 1, 2 y 3 (amistad, amistad de día, amistad de noche). Son las únicas comparaciones `CMP r0,#220` de esa rutina. Se admite cualquier umbral de 1 a 255 en esas tres instrucciones; la tabla de saltos y las ramas siguientes siguen dentro del complemento verificado.
- **Tiendas reparadas con la herramienta manual.** Un descriptor DRM6 v1 cuyos 26 punteros ya apuntan a la tabla ampliada (estado que deja `reparar_tiendas_XY.py`) se reconoce como el vector completo y se migra a v2 en la siguiente edición de tiendas, como cualquier v1.

### Convivencia

La forma de `DllBattle` de Persistent Items y el contrato común normalizan una instalación exacta de los caps, así que caps, mentas, iconos, Persistent Items y el recordador se admiten entre sí en cualquier orden de instalación, actualización y retirada.

### Sincronización con Trainer Level Caps

«Sincronizar con Trainer Level Caps» toma, para cada jefe, el cap de su regla de Trainer Level Caps (o su ace en una regla «Ace»). El Alto Mando usa el mayor de sus cuatro combates (IDs 187, 269, 270 y 271). Los caps nunca retroceden. Los valores de cada partida son configuración del usuario; no hay preset obligatorio.

## 2. Global Template y Batch

Acción `xy.player-level-caps`:

```json
{"Id":"xy.player-level-caps","Parameters":{"Caps":"16,30,37,45,47,52,65,78,82,85","Sync":"trainer-level-caps"}}
```

- `Caps`: diez enteros de 1 a 100 sin retroceder.
- `Sync`: `none` instala `Caps` tal cual; `trainer-level-caps` los recalcula con las reglas activas de `Trainer.LevelCaps` de la propia receta (si Trainer Level Caps está desactivado, se usan los `Caps` guardados).
- Se instala en el arranque nativo determinista después de mentas, iconos y Persistent Items, sin consumir RNG, y `FinalizeRecipe` comprueba que la tabla sigue instalada tras la reparación de integridad CRO/CRR.
- Una acción ya existente conserva sus parámetros; una nueva toma la tabla instalada en el proyecto o los niveles originales de los jefes.

## 3. Curva de entrenadores de Kalos y nivel mínimo 5

- `tools/story-chronology/xy_audit.py` corrige la cronología X/Y identificando cada entrenador por su equipo original: Ruta 12 y gimnasio de Témpera tras Corelia (Elisa, ID 151), gimnasio de Fluxus (Janelle, ID 248), Ruta 15 y siguientes tras Valeria (Molly y Mila, ID 403), arco del Team Flare al inicio de la ventana de Édel (Amapola 2, ID 344), y Ruta 21 y Calle Victoria tras Édel (Esmeralda, ID 536). Las seis variantes del rival de Calle Victoria se identificaron en los datos originales: Kalm 341–343 y Serena 593–595 (Altaria Nv. 58, inicial final Nv. 61). Se reubican 125 entrenadores; 7 firmas ambiguas no se tocan y constan en [XY_CRONOLOGIA_AUDITORIA.md](XY_CRONOLOGIA_AUDITORIA.md).
- La cronología se reconoce por estructura (785 registros y todos los entrenadores del perfil con equipo), no solo por los niveles originales de los jefes: un proyecto ya randomizado o editado conserva la curva.
- En las zonas inmediatamente posteriores a un jefe (arco Flare, Calle Victoria) ningún miembro del equipo baja del cap del jefe anterior.
- En X/Y ningún Pokémon de un equipo escalado por el motor queda por debajo del nivel 5. Se aplica justo después del nivel, antes de Progressive BST, evoluciones y movimientos. No afecta a equipos no escalados, registros vacíos o reservados, Pokémon salvajes, el jugador ni otros juegos.
- El motor WinForms que usa el Batch recibe la misma lógica y la corrección ya existente en WPF para reglas «Ace» (0) sin multiplicador de nivel (antes el cap era `ace × 0` y todo el equipo bajaba a nivel 1).

## 4. Restaurar clases de entrenador

Operación independiente en Mecánicas: devuelve la clase original de cada entrenador sin volver a randomizar su equipo. Solo cambia el byte de clase de `trdata`; especies, niveles, movimientos, habilidades, objetos y reglas se conservan. Las clases originales son una tabla acreditada por ID (idéntica en X e Y). Vista previa, historial y deshacer. La randomización de clases queda desactivada por defecto en las opciones nuevas de X/Y.

## 5. Better Movesets

Nueva opción «Probabilidad (%)» junto al check global, las categorías (normales, importantes, jefes), MT/MO, StrongStat y Smart Items. De 0 a 100 aplica esa probabilidad a todos los niveles y viaja en la plantilla de entrenadores (Global/Batch). `-1` (por defecto y en recetas anteriores) conserva la plantilla `trainer_better_movesets.txt`. Las reglas por entrenador siguen teniendo prioridad.

## 6. Pruebas

| Suite | Tipo | Resultado |
|---|---|---|
| `--xy-integration-only` | Sintética, también en `--synthetic-only` (CI) | 50 comprobaciones superadas. |
| `--requested-only` (cronología) | Sintética | 148 comprobaciones superadas, incluidas las nuevas de suelos, reconocimiento estructural y ubicaciones auditadas. |
| `--xy-integration-probe` | Archivos reales, copias aisladas | X (volcado de referencia) e Y: caps, mentas, iconos y Persistent Items en cuatro órdenes distintos, con actualización, retirada, reinstalación y deshacer LIFO byte a byte. X con otro texto inglés: caps, actualización, retirada y reinstalación. La copia de una ROM Y randomizada con V3.2, mentas, Persistent Items y tiendas reparadas: reconocida como instalada con su tabla, actualizada, retirada, reinstalada y deshecha byte a byte. Retirar la instalación V1 de una Y devuelve exactamente los seis archivos originales. Restauración de clases en X y en la Y randomizada. |
| `--xy-curve-probe` | Archivos reales en memoria | X original e Y randomizada con jefes ya re-nivelados, cuatro configuraciones de caps: 707 entrenadores situados entre el cap del jefe anterior y el siguiente, ninguno por debajo de 5, 59 entrenadores con suelo, postgame intacto y diferencias relativas conservadas. |
| `--xy-recipe-probe` / `--xy-rom-check` | Batch real (LegacyBatch), rebuild y reextracción | Receta de 19 acciones (15 originales con sus CSV, mentas, iconos, Persistent Items y Player Level Caps sincronizado; mentas en tiendas y suelo; Trainer Level Caps con cronología). X: 3 ROMs (semillas 1583207607, 540235006 y 644215315); Y: 2 ROMs (770248610 y 1886889428). Cada ROM: 12/12 comprobaciones (13 en las candidatas jugables). |

Ninguna de estas pruebas sustituye la validación dentro del juego.

## 7. Validación dentro del juego

El propietario aprobó en juego los 20 casos solicitados para esta entrega (30/11/2026). La aceptación es funcional: no se registra en qué título (X o Y) ni en qué candidata se comprobó cada caso, así que no se atribuye a ambos juegos por separado.

| Bloque | Casos | Resultado |
|---|---|---|
| Player Level Caps | Primer cap; bloqueo de experiencia; Caramelo Raro rechazado sin consumo; Repartir Experiencia; cambio de cap al obtener medallas; transición Alto Mando → Dianta → postgame | 6/6 |
| Mecánicas y tiendas | Compra y uso de mentas; iconos de mentas; Persistent Items; inventarios de tiendas ampliadas; recordador de movimientos | 5/5 |
| Entrenadores | Nivel mínimo 5; Elisa después de Corelia; gimnasio de Valeria; Molly y Mila; arco del Team Flare; Ruta 21 y Calle Victoria; rivales de Calle Victoria; restaurar clases; probabilidad de Better Movesets | 9/9 |

Alcance: es una aceptación por casos, en emulador. No acredita una validación independiente de cada caso en X y en Y, ni una partida completa con todos los eventos, consola, servicios online, otros volcados ni combinaciones de parches distintas de la receta.

## 8. Limitaciones conocidas

- Mentas y Persistent Items solo acreditan los textos del volcado con el que se generó su perfil. Un volcado de X con otro texto inglés (`a/0/7/4` distinto) se rechaza para mentas y Persistent Items; Player Level Caps sí lo admite porque no usa texto.
- 7 firmas de la cronología siguen sin asignar y conservan su ventana anterior: Amancio y Dean (Ruta 15), sin candidato; Gabrielle y Mable (Gruta Helada), Harry (gimnasio de Ástrid), Golbat del laboratorio y Scrafty de la guarida (arco Flare), con varios entrenadores que comparten el mismo equipo original. Resolverlas exige identificar cada encuentro en el juego; no se asignan por aproximación. La versión 2 del escalado las identifica con el walkthrough y los mapas del juego: [ESCALADO_ENTRENADORES_XY_V2.md](ESCALADO_ENTRENADORES_XY_V2.md).
- El volcado alternativo de X solo es compatible con Player Level Caps. Ampliar mentas y Persistent Items a él requiere acreditar antes su banco de texto; no se renormaliza el perfil para admitirlo.
- No se dispone de una referencia verdaderamente limpia de Pokémon Y: la copia usada como base tenía una instalación anterior de Player Level Caps en `code.bin`, `DllBattle.cro`, el CRR y el ExHeader (sus `trdata`/`trpoke` sí son originales). Una acreditación definitiva con archivos reales de Y requiere un volcado limpio.
- La validación jugable cubre los casos de la sección 7, no una matriz exhaustiva.
