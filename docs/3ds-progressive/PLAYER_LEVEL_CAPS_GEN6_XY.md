# Player Level Caps de Pokémon X/Y

## Estado y alcance

> **Actualización 30/11/2026.** Este documento conserva la investigación de #149. El instalador general, Global/Batch y la validación jugable aprobada (6/6 casos de Player Level Caps) están en [XY_INTEGRACION.md](XY_INTEGRACION.md). Los estados «pendiente» de abajo son históricos.

Investigación nativa (histórico: entonces **sin parche instalable ni candidato jugable**).
Seguimiento: [issue #148](https://github.com/joanjuz/Definitive-Randomizer/issues/148).
Base: `main` `f8f958432958df4a18b4ef482a7d5e1fe3f91b7c`, con #144 y #145.
Rama independiente: `feature/xy-player-level-caps`. XY-MINT #147 permanece separado.

El límite del jugador se obtiene del progreso de la historia y de una tabla
configurable. No se deriva de niveles de entrenadores, del escalado Progressive
BST ni del nivel vanilla de los líderes. No se han cambiado esos sistemas.

La base contiene `GamePlayerLevelCapService`, `Gen7LevelCapPatcher` y
`LevelCapPatch` para **USUM**. No se encontró un instalador nativo de Player
Level Caps de ORAS en esta base. El escalado de entrenadores y el parche de
Caramelos Raros de ORAS son funciones distintas. Se pueden reutilizar las
políticas de propuestas, transacciones, historial, detección e idempotencia de
USUM; no sus direcciones de RAM, offsets, payload ni condiciones de progreso.

El avance actual está limitado a herramientas de investigación de solo lectura,
perfiles observados por título y ejecución acotada del código original. No se
ha habilitado WPF, Global Template ni Batch para un parche inexistente.

## Partidas y progreso observado

Se inventariaron 29 copias de trabajo. Las 29 contienen game ID **25 (Y)**;
ninguna acredita una partida de X. El nombre del archivo no se usó como prueba
de versión. Tamaño: `0x65600`; pie `0x65400`; magic `FEEB` en `+0x10`.
Se comprobaron los metadatos de los 55 bloques y sus CRC16-CCITT, inicial
`0xFFFF`: **1595 CRC correctos**. Las huellas de los originales siguen
coincidiendo con las copias. No se publican partidas, nombres de entrenador,
identificadores personales ni contenidos de equipos/cajas.

| Dato serializado | Offset de archivo | Evidencia |
|---|---:|---|
| Versión | `0x14004` | 24=X, 25=Y; todos los recursos disponibles identifican Y |
| Medallas | `0x420C` | Máscaras de ocho pares antes/después |
| EventWork | `0x14A00` | 376 valores `u16` |
| EventFlags | `0x14CF0` | 3328 bits |
| Hall of Fame | `0x19400`, longitud `0x1B40` | No basta para identificar el instante inmediatamente posterior a Dianta |

Las transiciones de medallas observadas fueron
`00→01→03→07→0F→1F→3F→7F→FF`. Cada par de gimnasio confirma el incremento
correspondiente. Esto permite separar progreso de los niveles enemigos.

Los flags 375–378 se relacionan con la Liga: los pares disponibles de Narciso,
Tileo y Drácena activan respectivamente 376, 377 y 378. El par etiquetado como
Malva se conserva como observación, sin atribuirle una transición que no se
haya demostrado. **Los cuatro flags se borran al terminar Dianta**. Work 195
también vuelve a cero: no es un marcador permanente de partida completada.

En la segunda partida posterior a Dianta se activa el flag **2640**, aparece
contenido de Hall of Fame y work 220 pasa de 0 a 1. PKHeX identifica 2640 como
entrada al Salón de la Fama/acceso a Zygarde, y work 220 como evento de la
estación de Luminalia. En la primera partida posterior aún no aparecen esos
cambios. Falta acreditar cuándo se ejecutan respecto a la recuperación del
control del jugador; no se debe convertir una etiqueta de archivo en evidencia
de que ese instante ya es postgame.

### Fuentes del lector

Formato contrastado con PKHeX, commit
`a445d076ef0f34555aba6653cf8adb9bd1328587`:

- [SaveBlockAccessor6XY](https://github.com/kwsch/PKHeX/blob/a445d076ef0f34555aba6653cf8adb9bd1328587/PKHeX.Core/Saves/Access/SaveBlockAccessor6XY.cs).
- [EventWork6](https://github.com/kwsch/PKHeX/blob/a445d076ef0f34555aba6653cf8adb9bd1328587/PKHeX.Core/Saves/Substructures/Gen6/EventWork6.cs).
- [Misc6XY](https://github.com/kwsch/PKHeX/blob/a445d076ef0f34555aba6653cf8adb9bd1328587/PKHeX.Core/Saves/Substructures/Gen6/Misc6XY.cs).
- [Flags XY](https://github.com/kwsch/PKHeX/blob/a445d076ef0f34555aba6653cf8adb9bd1328587/PKHeX.Core/Resources/text/script/gen6/flags_xy_en.txt) y
  [works XY](https://github.com/kwsch/PKHeX/blob/a445d076ef0f34555aba6653cf8adb9bd1328587/PKHeX.Core/Resources/text/script/gen6/const_xy_en.txt).

Las descripciones externas apoyan la interpretación; no sustituyen los pares
de partidas ni la verificación del acceso nativo.

## Identidades nativas independientes

`tools/research/xy-player-level-caps/observed_profiles.json` registra por título
las huellas y tamaños de NCCH, exheader, `.code.bin`, `DllBattle.cro`,
`DllBag.cro`, `DllField.cro`, `static.crs`, `static.crr` y el catálogo de objetos
`a/2/2/0` (718 registros).

| Juego | Title ID NCCH | SHA-256 de `.code.bin` |
|---|---|---|
| X | `0004000000055D00` | `0F6D3E1D66CBCD55D46FA453DB4B6AA489E03C3537C6B24026F2A53AF142797A` |
| Y | `0004000000055E00` | `62554AC3D494F6A333D92B156AD239017114ECF95367A97DB57E251456692FE7` |

El `DllBattle.cro` observado comparte SHA-256
`9C07A3342DFBA4ADFC3569271D65FE9FAD88F1E271D5BA650179377E60D0A5A1`.
Esto no hace intercambiables las dependencias. El lector rechaza ejecutables
cruzados y recursos desconocidos. Es una restricción del experimento; la futura
admisión de ROM randomizadas deberá acreditar los rangos y dependencias de
cada hook, conservando los cambios ajenos y las comprobaciones de integridad.

## Rutas nativas identificadas

**Todos los offsets siguientes son de archivo**, salvo VA explícita. La base
de `.code.bin` se obtiene del exheader (`0x100000` en ambos perfiles). Para CRO,
la sección de texto empieza en archivo `0x180`; una instrucción en F se ejecuta
en `T + (F - 0x180)`, donde T es la sección cargada. No se fija una T real.

| Recurso / offset | Comportamiento comprobado / límite de la conclusión |
|---|---|
| DllBattle `0x726A0` | Paso de EXP/subida: nivel en actor `+0x18`; EXP actual en `+8`; entrada r1 apunta a EXP pendiente; r2 a delta de estadísticas |
| DllBattle `0x726B8` | `CMP r0,#100`; `BHS 0x72920`. La salida devuelve 0 y limpia 14 bytes de delta si r2 no es nulo |
| DllBattle `0x726E4` / `0x726EC` | Setup de crecimiento / consulta del umbral del siguiente nivel |
| DllBattle `0x7291C` | Setter de EXP del Pokémon; la rama sin subida guarda el total en actor `+8` |
| DllBattle `0x6510`, `0x64CB4`, `0x64D30` | Tres BL directos al paso de EXP. Los dos últimos repiten mientras devuelve 1; `0x6510` pertenece a una máquina de estados |
| DllBattle `0x64AA4`, `0x64D94` | Comparan con 100 un valor obtenido con selector `0x0F`; falta cerrar la cobertura de cada clase de receptor/Exp Share |
| code `0x29D744` | Incremento de nivel: consulta nivel con `0x68AE4`, suma r1, limita a 100; retorna si el nivel no cambia; calcula EXP y recalcula estadísticas |
| code `0x29D758` / `0x29D75C` | `CMP r5,#100` / `MOVHI r5,#100`. Una sustitución ingenua puede bajar un Pokémon que ya estaba por encima del cap |
| code `0x33DFC8` | BL directo al incremento, precedido por comprobación de parámetro de objeto `0x1D` y nivel anterior <100 |
| code `0x33ECCC` | Comprobación previa <100 después de consultar parámetro `0x1D`; ruta distinta de la aplicación |
| code `0x40170` | Lectura de EventFlag; rango persistente <`0xD00`, byte en bloque nativo `+0x2F4+(flag>>3)` |
| code `0x24EE18` | Construcción de contexto de batalla: copia `[r1+0x1C]` a `[contexto+0x7C]` |
| code `0x4EB04` | Getter de puntero global en VA `0x5E9E90`; constructor `0x6E8C`, inicialización de hijos `0x6AD4`. No acreditado todavía como acceso universal y vivo para todos los hooks |

Las importaciones se resolvieron desde las relocaciones del CRO y los exports
de `static.crs` de **cada título**:

| CRO / slot de escritura | VA de destino en `.code` | Uso |
|---|---:|---|
| DllBattle `0xA28` | `0x167DB0` | Setup de crecimiento |
| DllBattle `0xA30` | `0x167F98` | Umbral EXP por nivel |
| DllBattle `0x18A8` | `0x39D6E8` | Setter/clamp EXP y actualización de estadísticas |
| DllBag `0x42C` | `0x43EA8C` | Comprobación previa del objeto |
| DllBag `0x454` | `0x43DD28` | Aplicación del objeto |

Un BL directo no inventaría BLX, tail calls ni callbacks. El inventario no se
presenta como un grafo completo del motor.

```mermaid
flowchart TD
  A[DllBattle 0x6510: máquina de estados] --> E[0x726A0: paso EXP]
  B[0x64CB4: bucle] --> E
  C[0x64D30: bucle] --> E
  E --> D{Nivel >= 100}
  D -->|sí| F[Delta cero y retorno 0]
  D -->|no| G[Crecimiento y umbral siguiente]
  G --> H[Subida: retorno 1 o setter EXP: retorno 0]
  I[DllBag 0x428: preflight] --> J[code 0x33ECCC: nivel < 100]
  K[DllBag 0x450: aplicación] --> L[code 0x33DFB8: nivel < 100]
  L --> M[0x29D744: incremento y estadísticas]
```

### Medallas: diferencia entre archivo y RAM

Se identificaron los registros de comandos `BadgeGetFlag`, `BadgeSetFlag` y
`BadgeGetCount` de DllField mediante sus nombres y relocaciones internas:

- `BadgeGetCount`: función `0x597B0`; getter de contexto importado en `0x16C0`;
  sigue `[contexto+0x0C] → [main+0x1C] → [manager]` y suma `0x3410`.
- Tail call `0x2A78`, slot `0x2A7C`, resuelve a VA `0x4AF36C`.
- La función de conteo lee **un word en Misc nativo `+0x14`** y cuenta bits.
  El getter individual (slot `0x29FC`, VA `0x4AF324`) usa el mismo campo y
  rechaza índices >=8. Setter: slot `0x2A04`, VA `0x4339A4`.
- El dato en disco está en Misc `+0x0C`. No se debe usar ese offset en RAM.
- El getter de contexto de DllField resuelve a VA `0x3DCFC8`, cuyo puntero
  global está en VA `0x5AE748`. No es el mismo global que `0x5E9E90`.

El replay ejecuta la cadena original y el contador original, con un único stub
de contexto explícito. Esto acredita las operaciones de esa cadena bajo sus
precondiciones; no acredita aún la vida de ambos globals durante abortos,
carga de partida, Bolsa y todos los modos de combate.

### Comprobación previa de Caramelo Raro

`replay_preflight.py` ejecuta **la función original completa** en VA `0x43EA8C`,
incluido el decodificador nativo de parámetros en VA `0x4A22B8`, con el registro
real de Caramelo Raro (ID 50, 36 bytes) del catálogo de cada título. Solo se
sustituyen por contratos explícitos la asignación, carga/liberación del registro
y getters del Pokémon (estado sin alteraciones, HP 10, HP máximo100, nivel de
entrada y seis campos devueltos como cero). Una llamada desconocida aborta.

Resultados independientes X/Y, niveles 15/16/17/99/100: devuelve 1 por debajo de
100 y 0 a 100; consulta el parámetro `0x1D`; libera exactamente una vez el buffer
temporal; conserva stack, r4–r11, el registro de objeto y la memoria sintética
del Pokémon. A nivel 100 atraviesa seis consultas adicionales del getter con
selectores0–5 antes del rechazo: cambiar solo la comparación sin revisar su
continuación habría omitido parte de la comprobación.

Estos diez casos acreditan la ruta de **preflight original** bajo esos contratos.
No ejecutan la selección de huevos, la aplicación, la Bolsa ni el descuento de
inventario, y no son validación de un cap personalizado. Esa separación se
mantiene explícita en el resultado JSON.

## Diseño de hooks y barreras pendientes

No basta con cambiar el literal 100. El diseño necesita:

1. Resolver el cap desde medallas/progreso y la tabla personalizada, sin leer
   estructuras serializadas como si fueran objetos nativos.
2. Parar cada paso EXP al alcanzar el cap, conservando el retorno que termina
   los bucles. No bajar de nivel a un Pokémon que ya lo supere.
3. Cubrir preflight y aplicación de Caramelo Raro, además del incremento:
   impedir consumo sin efecto, recálculo parcial o bypass de la comprobación.
4. Conservar ABI, registros vivos, CPSR requerido por las ramas y la alineación
   del stack; comprobar todos los callers afectados.
5. Acreditar espacio ejecutable propio, sin apropiarse de padding únicamente
   por ser cero. Hay 292 bytes cero entre fin de texto declarado `0x43BEDC` y
   página `0x43C000`; **no se ha autorizado ni utilizado como code cave**.
6. Definir las transiciones Liga→Dianta→postgame y comprobar rematches/carga.
   Los marcadores transitorios de Liga no se deben tratar como permanentes.

Por estas carencias no se emite payload, parche parcial de dos instrucciones ni
ROM con un límite fijo. No se solicita todavía una batería de combates manuales.
El siguiente experimento acotado es cerrar el acceso al SaveManager vivo desde
los puntos EXP y Bolsa, verificar sus constructores/destructores y ejecutar los
contratos completos de preflight/aplicación con el cap por debajo del nivel.
Después se podrá preparar un candidato que el propietario valide en emulador.

La tabla de prueba solicitada se conserva en `test-caps.example.json`. No se
instala ni modifica defaults de la aplicación: 16/30/37/45/47/52/65/78/82/85.

## Integridad y convivencia

- Entradas originales intactas; herramientas de solo lectura, copias aisladas.
- NCCH X/Y y dependencias SHA independientes; ejecutables cruzados rechazados.
- `DllBattle.cro`, `DllBag.cro` y `DllField.cro` pasan sus cuatro hashes CRO en
  ambos perfiles observados. Nombre físico `DllBattle.cro` comprobado.
- Hash del encabezado Battle presente exactamente una vez en la tabla CRR.
  Esto **no valida la firma RSA ni acredita la política del cargador**. No se
  regeneran firmas ni se afirma compatibilidad hardware.
- No hay recursos modificados: instalación, actualización, reinstalación,
  desinstalación, reconstrucción y reextracción siguen pendientes.
- Persistent Items escribe `DllBattle.cro` `0x14854` y `0x148AC`, fuera del
  candidato EXP. La separación de offsets no acredita convivencia completa:
  faltan asignador de código, relocaciones, hashes y pruebas en ambos órdenes.
- XY-MINT #147 modifica también `code.bin`/DllBag. Debe probarse contra su
  versión final; no se cambió ni se incorporó su rama. El recordador permanece
  intacto. No se modificaron servicios ni payloads USUM.

## Validación reproducible

Desde la raíz del repositorio:

```powershell
python -m unittest discover -s tools/research/xy-player-level-caps -p 'test_*.py' -v
python tools/research/xy-player-level-caps/save_audit.py 'COPIA_DEL_SAVE' --game Y
python tools/research/xy-player-level-caps/save_audit.py 'ANTES' 'DESPUES' --game Y --compare
python tools/research/xy-player-level-caps/native_inventory.py 'RAIZ_PRIVADA_X'
python tools/research/xy-player-level-caps/native_inventory.py 'RAIZ_PRIVADA_Y'
python -m pip install -r tools/research/xy-player-level-caps/requirements-replay.txt
python tools/research/xy-player-level-caps/replay_native.py 'RAIZ_PRIVADA_X'
python tools/research/xy-player-level-caps/replay_native.py 'RAIZ_PRIVADA_Y'
python tools/research/xy-player-level-caps/replay_preflight.py 'RAIZ_PRIVADA_X'
python tools/research/xy-player-level-caps/replay_preflight.py 'RAIZ_PRIVADA_Y'
```

La raíz privada contiene `ncchheader.bin`, `exheader.bin`, `ExeFS/.code.bin` y
las dependencias `RomFS/...` del manifiesto. Se usan copias autorizadas; no se
incluyen en Git ni se descargan en CI.

Resultados de esta fase:

- **11 pruebas Python sintéticas**: identidad X/Y, cruce, tamaño, magic,
  mutación en cada uno de los 55 bloques, metadatos falsos, límites de índices,
  medallas, separación Hall of Fame/Liga y BL ARM firmado/condicional.
- **29 saves reales Y / 1595 CRC**, sin escrituras ni datos de equipo publicados.
- **48 replays por título, 96 en total**: 30 combinaciones de nivel/flag/base CRO
  y 18 cadenas de conteo de medallas. Niveles 15/16/17/99/100, flags375/378/3327,
  ambas bases sintéticas `0x1800000` y `0x1C00000`, máscaras de cero a ocho
  medallas. Ejecutan código original con imports/stubs documentados; no ejecutan
  un hook ni prueban un cap de16: el original permite seguir al nivel16.
- **10 replays completos de preflight de Caramelo Raro**, cinco por título,
  con su registro real y contratos de getters/asignación explícitos.
- Rechazo real de `.code.bin` cruzado y nombre físico `DLLBattle.cro` en copias
  de X e Y, sin alterar sus originales.
- CI añade el lector sintético. El replay comercial queda local; no se suben
  fixtures comerciales a CI. El estado del último commit se informa en el PR.
- Build Release del runner y sus dependencias: 0 errores, 1 advertencia CS0675
  en `NdsMapRenderChecks.Synthetic.cs`, sin cambios en ese archivo.
- Regresiones del runner propio aprobadas: `--player-caps-recipe-only` **130**,
  `--gen6-persistent-items-only` **122**, `--map3ds-reminder-only` **72** y
  `--patch-capability-only` **129**. No se ejecutó `dotnet test` ni emulador.

## Matriz jugable (histórica)

Resultado posterior: ver la sección «Validación dentro del juego» de [XY_INTEGRACION.md](XY_INTEGRACION.md). La tabla siguiente conserva la matriz original de #149; los casos no cubiertos por esa validación siguen sin resultado individual.

| Caso | X | Y |
|---|---|---|
| Menor / igual / mayor al cap personalizado | Pendiente | Pendiente |
| EXP normal y Repartir Exp.; premio que atraviesa varios niveles | Pendiente | Pendiente |
| Caramelo Raro: éxito debajo, rechazo sin consumo en/encima | Pendiente | Pendiente |
| Evoluciones y aprendizaje al llegar al límite | Pendiente | Pendiente |
| Ocho gimnasios, Liga, Dianta, postgame y rematches | Pendiente | Pendiente |
| Guardar/cerrar/cargar; cambio de etapa con saves anteriores | Pendiente | Pendiente |
| PI, mentas, tabla de tipos y Escudo Real; ambos órdenes | Pendiente | Pendiente |
| Instalar/actualizar/reinstalar/deshacer y ROM randomizada | Pendiente | Pendiente |

**Candidatos jugables: ninguno.** No abrir los artefactos ARM como ROMs ni
atribuirles la aceptación de Persistent Items o mentas. El cierre exige la
validación jugable del propietario y mantener el PR en borrador hasta entonces.
