# Catálogo de perfiles oficiales (`definitive-randomizer-official-catalog`, versión 2)

Contrato de la aplicación para distribuir perfiles oficiales. No forma parte de [Profile V2](PROFILE_V2.md) ni lo modifica: cada perfil oficial es un documento Profile V2 ordinario, y este manifiesto lo describe, lo protege con su SHA-256 y elige qué documento y qué operaciones corresponden a un proyecto.

**Estado:** el servicio de carga, validación y selección, comprobado con datos sintéticos (`--official-catalog-only`); el catálogo real en `profiles/official/`: OF-03 desde P2.2-C y los otros siete perfiles de Preview 5 desde P2.2-I (`2026.12-of05`; complementos en `2026.12-of06`, curvas de OF-04 y OF-05 en `2026.12-of07` y `2026.12-of08`), los ocho perfiles de Espada/Escudo (`2026.12-of10`), y su distribución dentro de la aplicación con la sección «Oficiales» del gestor de perfiles (P2.2-D). Código: `OfficialCatalog.cs` (`3DS.Progressive.App/Services`) y `ProfileManagerView.cs`.

## Distribución

- Los documentos y el manifiesto `official-profiles.json` son recursos **de solo lectura** de la aplicación. El servicio solo lee: nunca repara, reescribe ni completa un recurso.
- El catálogo va ligado a la versión de la aplicación. Un manifiesto con otra `appVersion` se rechaza (`catalog-version`). Un documento oficial que el catálogo cargado no lista (de otra versión o editado) es un perfil de usuario: `Official(documento)` devuelve `null`.
- La aplicación incrusta `profiles/official/*` byte a byte como recursos (`ThreeDS.Progressive.OfficialCatalog.<archivo>`) y los carga una vez con `OfficialCatalogResources`, que usa `Load(byte[], Func<string, byte[]?>)`. Si la carga falla (huella, versión o formato), la aplicación sigue funcionando: el gestor muestra el motivo en una línea y no ofrece perfiles oficiales.

## Manifiesto

Objeto JSON en UTF-8 (se admite BOM), de 4 MiB como máximo, con propiedades en camelCase. Se rechazan las propiedades desconocidas o repetidas, los tipos incorrectos y los valores obligatorios ausentes, igual que en la lectura estricta de Profile V2.

| Propiedad | Contenido |
| --- | --- |
| `format`, `version` | `definitive-randomizer-official-catalog` y `2`. Solo se lee la versión 2 (`version-unsupported`): la 1 no tenía avisos de familia. |
| `catalogVersion` | Versión del catálogo, de 1 a 40 caracteres. |
| `appVersion` | Versión de la aplicación, sin el sufijo `+commit`. |
| `profiles` | Lista de perfiles. |

**Perfil.**

| Propiedad | Contenido |
| --- | --- |
| `key` | `OF-` y dos dígitos. Única en el catálogo. |
| `name` | Nombre, de 1 a 120 caracteres. |
| `families` | Lista de familias (`XY`, `ORAS`, `SM`, `USUM`, `SWSH`), sin repetir. |
| `addons` | Complementos del perfil. |

**Familia.**

| Propiedad | Contenido |
| --- | --- |
| `family` | Familia de Profile V2. |
| `status` | `complete` o `reduced`. |
| `missing` | Piezas que faltan en esta familia: vacía en `complete` y no vacía en `reduced`. |
| `documents` | Documentos de la familia. |
| `warnings` | Opcional. Avisos de la selección por defecto en esta familia, de 1 a 400 caracteres, sin repetir. |

**Documento.**

| Propiedad | Contenido |
| --- | --- |
| `file` | Nombre `*.drprofile.json`, sin carpetas. Único en el catálogo. |
| `sha256` | SHA-256 de los bytes del documento, en mayúsculas. |
| `titles` | Títulos del proyecto que eligen este documento (`X`, `Y`, `OR`, `AS`, `S`, `M`, `US`, `UM`). |
| `default` | Identidades de las operaciones de la selección por defecto. |
| `addons` | `[{ addon, operations }]`: operaciones independientes de cada complemento. |
| `variants` | `[{ base, options: [{ addons, operation }] }]`: variantes precompuestas. |

**Complemento.**

| Propiedad | Contenido |
| --- | --- |
| `key` | Minúsculas, cifras y guiones, de 1 a 48 caracteres. |
| `name` | Nombre visible. |
| `families` | Familias del perfil en las que se aplica. |
| `conflicts` | Complementos con los que es incompatible. Se declaran en los dos sentidos. |
| `warnings` | Avisos que se devuelven al elegirlo, por ejemplo el de los selectores de entrenadores con la tabla de tipos inversa. |

## Documentos

Al cargar el catálogo, cada documento:

- existe, no pasa de 4 MiB y su SHA-256 coincide con el manifiesto (`document-missing`, `document-too-large`, `document-altered`);
- pasa el lector estricto de Profile V2 (`document-invalid`, con el código del lector);
- declara como destino su familia con todos sus títulos (`document-target`). Profile V2 identifica el proyecto solo por su familia, así que el título lo elige el manifiesto y no el documento;
- usa semilla `dr-seed-1` con política `per-run` (`seed-policy`). Fijar o compartir una semilla es una acción del usuario sobre una copia;
- tiene la identidad determinista `Id(clave, "profile", archivo)` (`profile-id`).

**Identidades deterministas.** `Id(partes…)` son los 16 primeros bytes del SHA-256 de `definitive-randomizer-official-catalog-1` seguido de las partes, todo separado por saltos de línea y en UTF-8. Se escriben como GUID de versión 8 con la variante de RFC 9562. Una operación usa `Id(clave, "operation", ranura)`. Es la misma en todos los documentos del perfil, así que una regla deriva la misma semilla en cada familia y título con la misma semilla de ejecución.

## Documentos por título

Los títulos de cada familia se reparten entre sus documentos, cada uno exactamente una vez (`titles-coverage`). Además, se aplican estas reglas (`title-policy`):

| Familia | Regla |
| --- | --- |
| USUM | Un documento por título. |
| SM, SWSH | Un solo documento. |
| XY | Dos documentos si y solo si alguno lleva `patch.player-level-caps` o `patch.persistent-items`. Un documento con esos tipos sirve a un solo título. |
| ORAS | `patch.rare-candy` solo en el documento de Rubí Omega. Se separa en dos solo si lo lleva. |

**Título del proyecto.** Se lee el Title ID de la cabecera NCCH del proyecto (`ncchheader.bin`, `HeaderNCCH0.bin` o `HeaderNCCH.bin`, excluido el contenedor NCSD), como hacen los instaladores. Los títulos reconocidos son X/Y, Rubí Omega/Zafiro Alfa y Ultra Sol/Ultra Luna. Sol y Luna no necesitan título porque tienen un solo documento. En Espada/Escudo, el Title ID sale de la identidad del proyecto (`main.npdm`).

## Complementos y variantes

- Un **complemento independiente** añade operaciones del documento que no están en la selección por defecto.
- Un complemento que **reconfigura una operación** usa variantes precompuestas. La base está en `default` o, desde `2026.12-of09`, entre las operaciones de un complemento; en ese caso cada opción nombra ese complemento y al menos otro, y solo cuenta si ese complemento está elegido. Cada opción es otra operación del documento con su combinación de complementos, y la base y todas sus opciones son incompatibles entre sí en `conflicts`, al menos en un sentido (`variant-not-exclusive`). Las opciones no están en `default` ni son operaciones independientes; cada combinación aparece una sola vez (`variant-invalid`).
- Cada complemento que se aplica a una familia tiene operaciones en todos sus documentos (`addon-invalid`).
- La selección por defecto, y la de cada complemento por separado, deben ser selecciones válidas del documento (`ProfileV2.SelectionProblem`), o el catálogo se rechaza (`selection-invalid`).

## Selección

`Select(clave, proyecto, complementos)`, o con la familia y el Title ID explícitos:

1. Perfil y familia (`profile-unknown`, `family-unsupported`).
2. Documento. Si la familia tiene uno solo, se usa aunque no se conozca el título. Si tiene varios, se exige el título (`title-unknown`). Un título de otra familia siempre se rechaza (`title-mismatch`).
3. Complementos conocidos, aplicables a la familia y compatibles entre sí (`addon-unknown`, `addon-inapplicable`, `addons-conflict`).
4. Se parte de `default` y se añaden las operaciones independientes de los complementos elegidos. En cada variante con algún complemento elegido, la opción con exactamente esa combinación sustituye a la base (`variant-missing` si no existe). Una variante cuya base es de un complemento se ignora si ese complemento no está elegido o si es el único de sus opciones que lo está.
5. Se comprueba con `ProfileV2.SelectionProblem` (`selection-invalid`).

El resultado es el documento, las identidades seleccionadas en el orden del documento, los complementos y los avisos, en este orden: si la familia es `reduced`, el que nombra sus piezas ausentes; los de la familia (`warnings`), elija o no complementos; los de los complementos elegidos. La selección se aplica con `ProfileRunner` o `ProfileBatch` como cualquier selección parcial: no hay otro motor y el informe la declara como cobertura `partial`.

## Perfiles incluidos

`profiles/official/` contiene el manifiesto del catálogo `2026.12-of13` y los documentos de diez perfiles. Los de 3DS son los de `2026.12-of09`, sin cambios; los de Espada/Escudo se describen en «Espada/Escudo», los de DS en «Nintendo DS» y los de Diamante Brillante y Perla Reluciente en su apartado. Todos son para la versión de la aplicación del manifiesto. OF-09 (Inverse Vanilla) y OF-10 (Inverse Chaos) son OF-01 y OF-07 con la tabla de tipos inversa como última operación; los otros ocho perfiles tienen el complemento `inverse` (Combates inversos), que añade esa misma operación. La tabla se valida analizando los archivos generados: celdas invertidas y, en Gen6, `DllBattle.cro` y su entrada de `static.crr` coherentes.

| Perfil | XY | ORAS | SM | USUM |
| --- | --- | --- | --- | --- |
| OF-01 Vanilla Plus | X, Y | OR, AS | 1 · `reduced` | US, UM |
| OF-02 Classic Randomizer | X, Y | 1 | 1 | US, UM |
| OF-03 Definitive Progressive | X, Y | OR, AS | 1 | US, UM |
| OF-04 Progressive Nuzlocke | X, Y | OR, AS · `reduced` | 1 · `reduced` | US, UM |
| OF-05 Hardcore Nuzlocke | X, Y | OR, AS · `reduced` | 1 · `reduced` | US, UM |
| OF-06 Competitive Challenge | X, Y | OR, AS | 1 | US, UM |
| OF-07 Chaos Randomizer | 1 | 1 | 1 | US, UM |
| OF-08 Metronome Challenge | 1 | 1 | 1 | US, UM |
| OF-09 Inverse Vanilla | X, Y | OR, AS | 1 · `reduced` | US, UM |
| OF-10 Inverse Chaos | 1 | 1 | 1 | US, UM |

«X, Y» y «OR, AS» indican un documento por título (`OF-0n.XY.X`, `OF-0n.XY.Y`, `OF-0n.ORAS.OR`, `OF-0n.ORAS.AS`); «1», un documento para la familia (`OF-0n.XY`, `OF-0n.ORAS`, `OF-0n.SM`). Se separan por título los perfiles con piezas de un título, también en un complemento: Persistent Items o Player Level Caps en X/Y y el caramelo infinito de Rubí Omega. USUM siempre tiene un documento por título. Las familias `reduced` nombran lo que les falta:

- OF-01 y OF-09 en SM: Persistent Items, Caramelo Raro reutilizable e intercambios que aceptan cualquier Pokémon.
- OF-04 y OF-05 en ORAS: Player Level Caps.
- OF-04 y OF-05 en SM: Player Level Caps, Persistent Items y Caramelo Raro reutilizable.

Cada documento solo lleva configuración, identidades, huellas (SHA-256) y posiciones; ningún byte, texto ni tabla del juego. Por eso:
- Pickup no lleva `Rates` ni `Rows`: se conservan las probabilidades del proyecto.
- La plantilla de entrenadores de SM y USUM lleva `CurrentAceLevel` 0: el motor lee el as del juego.
- En USUM, `statics.totem-level-caps` lleva una sola regla, la de calibración P2.2-F. El resto de tótems y Ultra Necrozma conservan su nivel.
- En USUM, `patch.player-level-caps` repite su tabla de hitos en `Parameters.Flags`. Es la tabla de Progressive, no datos del juego: el escáner la acepta solo si coincide con `Settings.Table`.
- Quedan fuera las clases de entrenador de X/Y: sobre un juego limpio no cambian nada.
- Al documento de Zafiro Alfa no le pasa nada si se aplica a Rubí Omega (da Rubí Omega sin caramelo). La selección por título del catálogo es la que lo impide.

La selección por defecto de OF-03 es la de `2026.12-of04`, operación por operación y byte a byte; sus documentos cambian solo porque llevan las operaciones de sus complementos (`generator` `2026.12-of06`). Desde `2026.12-of04` (calibración P2.2-F, Estándar):
- Los tramos de BST desde el nivel 31 son más bajos, en salvajes y entrenadores.
- Level Up Moves lleva `Settings.PowerCaps` con la tabla Estándar de Progressive Move Power.
- La plantilla de entrenadores de SM y USUM activa `LevelCaps.StoryGuard`.
- En X, Y, Rubí Omega y Zafiro Alfa, el alcance de `field-items.randomize` deja fuera las posiciones con Caramelo Raro, que se conservan.

OF-04 (curva Suave) y OF-05 (curva Exigente) son OF-03 con los seis tramos de BST, la tabla de Move Power (entrenadores y `PowerCaps` de Level Up), la potencia de curva de X/Y y la distancia con los entrenadores anteriores de su curva, la guardia de historia Gen7 y estos cambios:
- Player Level Caps en X/Y y USUM, en el bloque de calidad de vida (antes de todo lo aleatorio) y calculado sobre el juego limpio (ver «Topes del jugador»). Detrás de los entrenadores, su precondición sobre `static.crr` en X/Y registraría los CRO de los regalos y estáticos aleatorios y otra semilla la rompería.
- Catch Zones en X/Y y ORAS.
- OF-04: experiencia al 150 %; movimientos mejorados y Smart Items solo en jefes; sin seis Pokémon obligatorios.
- OF-05: IV e IA máximos, seis Pokémon, movimientos, objetos (calidad competitiva) y estadísticas mejorados en todas las categorías, evolución completa desde el nivel 35, niveles +10 % y, en Gen6, tiendas sin Cápsula Habilidad. El último tramo de BST es 51–100 con 500–720: el editor no tiene un séptimo tramo para dejar libre el BST desde el nivel 60.

Desde `2026.12-of07` (D-06):
- **Suave:** todos sus tramos de BST quedan por debajo de los de Estándar. Cambian los tres últimos: 31–40 con 300–480, 41–50 con 340–530 y 51–100 con 380–640.
- **Exigente:** el tramo 21–30 empieza más abajo (300–470, antes 310–480) para suavizar el paso desde el nivel 20.

Desde `2026.12-of08` (P2.3, versión `1.1.0-preview.5`):
- **Exigente:** el tramo 31–40 usa 340–510 (antes 380–550), para que ningún salto de mediana entre tramos destaque sobre los demás.
- **OF-04 en USUM:** el tope de una prueba no supera el del siguiente jefe (ver «Topes del jugador»).
- Cambian solo los documentos de OF-04 y OF-05. En las demás familias de OF-04 la configuración es la misma y solo cambian la versión del generador y las fechas. Los demás perfiles, con sus complementos y sus entradas del manifiesto, conservan sus bytes, incluida la `minApp` con la que se publicaron.

**Topes del jugador.** OF-04 usa los ases de los jefes del juego limpio. OF-05 sube los niveles un 10 %, así que cada tope es el nivel más alto del equipo que el motor de entrenadores da a ese jefe con las opciones del perfil: incluye el +10 %, su redondeo (hacia abajo) y, en Gen7, la guardia de historia. La autoría ejecuta el motor sobre el juego limpio, sin escribir nada, con dos semillas que deben dar los mismos niveles: los topes no dependen de la semilla. Después de aplicar los entrenadores, comprueba cada tope con el nivel real del jefe.

En USUM, las pruebas no tienen entrenador y conservan el nivel fijo de la tabla, salvo que supere el del siguiente jefe: como un tope nunca baja, arrastraría a todos los siguientes. La regla vale para OF-05 (`2026.12-of07`) y para OF-04 (`2026.12-of08`):
- **OF-05:** solo afecta a la última prueba, que pasa de 66 a 60.
- **OF-04:** afecta además a otras dos pruebas, que bajan un nivel (29 a 28 y 42 a 41), y la última pasa de 66 a 60.

Ultra Necrozma conserva su nivel, 60, que es el mínimo de todo lo que le sigue. Por eso un jefe posterior con un nivel máximo menor tiene tope 60. El complemento `player-level-caps` de OF-03 conserva su tabla anterior.

OF-01 y OF-06 mantienen las especies de los entrenadores (`CHK_RandomPKM=0`, con «Megaevoluciones de historia» desactivado en Gen6) y solo cambian movimientos, objetos y estadísticas. En USUM el motor deja siempre un solo Pokémon en el primer combate de Hau.

En Sol/Luna y Ultra Sol/Ultra Luna, las MT, los tutores y las tiendas de OF-02 y OF-07 conservan la semilla registrada (H-01): esa parte sale igual en cada ejecución. Lo dicen los avisos de familia del manifiesto y, además, la descripción del documento.

### Complementos (`2026.12-of06`)

Cada complemento añade operaciones que ya estaban en el documento; la selección por defecto no cambia. Hasta `2026.12-of08`, OF-04, OF-05, OF-07 y OF-08 no tenían complementos; desde `2026.12-of09` los ocho tienen `inverse`, y OF-09 y OF-10 no tienen complementos.

| Perfil | Complemento | Familias | Qué añade |
| --- | --- | --- | --- |
| OF-01 | `catch-zones` Catch Zones | XY, ORAS | `patch.catch-zones`. |
| OF-01 | `shiny-boost` Shiny Boost | todas | `patch.shiny-rate` con 4 tiradas. |
| OF-02 | `qol` Calidad de vida | XY, SM, USUM | Los parches de calidad de vida de la familia, salvo los intercambios que aceptan cualquier Pokémon (OF-02 ya aleatoriza los intercambios). Por Persistent Items, OF-02 tiene un documento por título en X/Y. En ORAS no se aplica: la única pieza común sería el caramelo de Rubí Omega. En USUM, los tutores tienen una variante para este complemento (ver abajo). |
| OF-03 | `player-level-caps` Player Level Caps | XY, USUM | `patch.player-level-caps`, sincronizado con los topes de la curva Estándar. Incompatible con el siguiente. |
| OF-03 | `gen7-machines-shops` MT, tutores y tiendas aleatorios | SM, USUM | MT y su compatibilidad, tutores de USUM y tiendas normales. Conservan su semilla registrada (H-01): el complemento lo avisa. |
| OF-06 | `random-species` Especies aleatorias (Competitive Random) | todas | Variante de los entrenadores: la misma operación con especies aleatorias de BST parecido, en lugar de la que mantiene las especies. |

Para generarlos, la autoría parte de los documentos publicados, que conserva byte a byte, y aplica cada complemento por separado en orden canónico. Solo añade las operaciones nuevas, en su posición. Una variante se coloca detrás de su base y declara el conflicto con ella.

**Precondiciones.** Los parches registran los bytes que cambian (`record`) o la huella del archivo (`file`), y se comprueban contra el estado que dejan las operaciones anteriores. Si un complemento cambia bytes que una operación posterior registra, pasa esto:
- Si la operación posterior es de la selección por defecto, recibe una variante precompuesta para ese complemento, capturada con él. Es el caso de los tutores de OF-02 en USUM: sus parches de calidad de vida cambian `static.crr` antes que ellos.
- Si es de otro complemento, la autoría captura los dos juntos y la operación posterior recibe una variante para esa pareja (desde `2026.12-of09`). Es el caso de OF-03 en USUM: Player Level Caps y «MT, tutores y tiendas» cambian CRO cuyas huellas guarda la misma tabla de `static.crr`. Dos complementos solo se declaran incompatibles si no se pueden componer.
- Cualquier otro caso es un error, tanto en la autoría como en `--official-catalog-only`.

La autoría planifica cada documento en sus títulos con la selección por defecto, con cada complemento por separado y con todos a la vez si son compatibles. Desde `2026.12-of09`, la selección por defecto que cambia en una versión (los salvajes progresivos de Gen7 con `FormBST`) se vuelve a capturar en lugar de conservarse.

Quedan fuera, con su motivo:
- Megaevolución temprana: solo existe la variante histórica; no actualiza `static.crr` y su combinación con Persistent Items y Mega Ability Sync en `Battle.cro` no está acreditada.
- Tipos y habilidades aleatorios como complementos: el diseño no los propone para un perfil, y una segunda aleatorización de datos personales dependería del orden.
- Smart Items: cambia la operación de entrenadores y el diseño no lo propone como complemento.
- Enfermera en mapas: necesita una lista de mapas y capturas por mapa; Sol/Luna no tiene editor de mapas.
- Recordador mejorado en X/Y y ORAS: solo existe como edición de mapa; en Sol/Luna no es viable.
- Mentas: ya forman parte de la calidad de vida de USUM.
- Calidad de vida para OF-07 y OF-08, y Mega progresiva para OF-04: el diseño no los propone o no existen.
- «Metronome aleatorio» para OF-08: ya es la selección por defecto.

## Sección «Oficiales» del gestor

El gestor de perfiles muestra, encima de la biblioteca, los perfiles del catálogo para la familia del proyecto abierto. Para cada uno elige el documento con `Select` y el Title ID de la cabecera NCCH (`TitleIdOf`). Si la familia tiene un documento por título y el título no se identifica, el perfil aparece como no disponible, con el motivo.

- **Solo lectura (D-11).** Un perfil oficial se abre en el mismo panel que los perfiles de usuario, pero sin editar, guardar, reemplazar ni retirar, y sin marcar operaciones sueltas. La selección la fijan la selección por defecto y los complementos.
- **Lo que se muestra:** nombre, descripción, documento y título; estado `complete` o `reduced`, con las piezas ausentes como primer aviso; los avisos de la familia; operaciones; complementos con lo que añaden, sus variantes, sus conflictos y sus avisos. Una combinación incompatible se rechaza con su código y la selección no cambia. Los complementos se eligen antes de planificar.
- **Guía de niveles.** Al aplicar, `level-caps.txt` se lee del proyecto ya modificado, así que sigue lo elegido. La cabecera nombra el perfil, el catálogo, los complementos («ninguno» si no hay) y la semilla.
- **Deshacer y rehacer.** Tras deshacer o rehacer una aplicación, la guía sigue al historial. Una aplicación que reescribe archivos de más de 256 MiB (en Gen7, los de salvajes y objetos de campo) no tiene todos sus puntos de restauración y no se puede deshacer entera, como cualquier aplicación del gestor. Si sigue vigente alguna aplicación de perfil, se regenera con el estado actual y nombra la más reciente (su perfil y su semilla; los complementos no constan en el historial). Si no queda ninguna, se borra. Un fallo de la guía no deshace el cambio.
- **Ejecutar.** Planificar y aplicar siguen el mismo camino que un perfil de usuario (`ProfileRunner`): no hay una ruta de ejecución propia. Cada ejecución sortea una semilla maestra nueva (D-02), que aparece en el plan y queda en el historial con la aplicación (`HistoryApplication.Master`).
- **Duplicar para editar (D-11).** `ProfileV2.Duplicate` crea una copia con identidad nueva, el nombre con «(copia)» y `provenance.duplicatedFrom` igual a la identidad oficial. Se guarda en la biblioteca del usuario, donde es un perfil de usuario: `Official(copia)` devuelve `null`.
- **Otra versión (D-12).** Si el catálogo no corresponde a la versión de la aplicación, la sección lo dice en una línea y no ofrece nada que ejecutar.

## Espada/Escudo (`2026.12-of13`)

Un documento por perfil (`OF-0n.SWSH`) sirve a las dos ediciones: las opciones no dependen de la edición y las reglas por entrenador nombran a los líderes de ambas. Solo usa tipos `nx.*` ([SWSH_PROFILE_V2.md](SWSH_PROFILE_V2.md)), en el orden que exige la receta: aleatorias y, al final, `nx.runtime.*`.

| Perfil | Estado | Complementos |
| --- | --- | --- |
| OF-01 | `reduced` | `no-affection`, `no-dynamax` |
| OF-02 | `complete` | `no-affection`, `no-dynamax` |
| OF-03 | `reduced` | `no-affection`, `no-dynamax`, `raids`, `dynamax-adventures`, `runtime-caps` |
| OF-04, OF-05 | `reduced` | `no-affection`, `no-dynamax`, `raids`, `dynamax-adventures`, `no-runtime` |
| OF-06 | `complete` | `no-affection`, `no-dynamax`, `raids`, `dynamax-adventures`, `random-species` |
| OF-07, OF-08 | `complete` | `no-affection`, `no-dynamax` |

- **Sin OF-09, OF-10 ni `inverse`:** no hay editor de la tabla de tipos en esta familia.
- **Movimientos de entrenador.** Casi todos los Pokémon de entrenador llevan cuatro movimientos explícitos. Los perfiles que cambian especies usan `MinMovePower=1` para que el motor los saque de la lista de la especie nueva. El editor tiene además «Movimientos de la especie nueva» (`SpeciesMoves`), activada por defecto: sin otra regla de movimientos, un Pokémon con especie nueva lleva los últimos cuatro que aprende a su nivel. Las recetas y los perfiles anteriores no la llevan y dan el mismo resultado.
- **Módulo de ejecución.** OF-04 y OF-05 llevan `nx.runtime.options` por defecto y solo se exportan para Ryujinx. `no-runtime` es una variante que lo sustituye por `nx.runtime.remove`, para poder exportar con el formato de Atmosphère.
- **Pendiente en los `reduced`:** objetos persistentes y Caramelo Raro reutilizable. La eclosión rápida (`QuickHatch`) está en OF-01 y OF-03–OF-06, y la potencia de los movimientos por nivel sigue la curva en OF-03, OF-04 y OF-05.
- **OF-08.** `nx.data.random` con `Metronome` en la sección Level Up deja una sola entrada, Metrónomo a nivel 1, en cada lista existente. Va antes de los entrenadores.
- **Copias.** «Duplicar para editar» guarda solo las operaciones seleccionadas, porque las variantes se excluyen entre sí. Conserva sus identidades: con la misma maestra, la copia da el mismo mod.
- **Batch.** El manifiesto del lote registra las operaciones elegidas en `Profile.Operations`.
- **Autoría.** `--official-author` genera los documentos solo con opciones, sin extracciones; `--official-catalog-only` y `--swsh-profiles-only` comprueban que coinciden con los del repositorio y que los de 3DS conservan sus bytes. `--swsh-official-real` los aplica y analiza en una extracción.

## Nintendo DS (`2026.12-of13`)

Cada juego es una familia con su documento (`OF-0n.D`, `.PT`, `.HG`, `.B`, `.W`, `.W2`). Solo usa tipos `nds.*` ([NDS_PROFILE_V2.md](NDS_PROFILE_V2.md)). La autoría está en `NdsOfficialAuthoring.cs`.

| Perfil | Estado | Le falta |
| --- | --- | --- |
| OF-02, OF-07, OF-08, OF-10 | `complete` | — |
| OF-01, OF-03, OF-09 | `reduced` | intercambios abiertos y objetos persistentes |
| OF-04, OF-05 | `reduced` | lo de OF-03 y los límites de nivel del jugador; en OF-04, también la experiencia al 150 % |
| OF-06 | `reduced` | intercambios abiertos |

- **Combates inversos.** OF-09 y OF-10, y el complemento `inverse` en los otros ocho, invierten la tabla de tipos con `nds.tweaks` (`TypeChart`).
- **Potencia progresiva.** OF-03, OF-04 y OF-05 limitan la potencia de los movimientos por nivel y de los entrenadores con la tabla de su curva, la misma de 3DS.
- **Calidad de vida.** `quality-of-life` (OF-01, OF-03–OF-06 y OF-09): los huevos eclosionan en un ciclo y el Caramelo Raro cuesta 10 en las tiendas. Este último sustituye al Caramelo Raro reutilizable de 3DS.
- **Niveles antes que especies.** `trainer-levels` ajusta los niveles según la historia y, después, `trainers` elige especies, evoluciones y movimientos con el nivel final.
- **OF-05.** Los líderes y el Campeón van al nivel de la cronología ×1,1; los cuatro del Alto Mando, a ese nivel más su orden. El resto sube hacia ellos.
- **Complementos.** `quick-play` en Gen4 (texto instantáneo y correr desde el principio; en Platino, Mundo Distorsión corto) y `random-species` en OF-06. Gen5 no tiene `quick-play` porque su ARM9 no se modifica.
- **Objetos del suelo.** Se barajan: el conjunto de objetos del juego no cambia.
- **Comprobación.** `--nds-official-only` con datos sintéticos y `--nds-official-real` con una ROM limpia.

## Diamante Brillante y Perla Reluciente (`2026.12-of13`)

Una familia de la plataforma `switch`, `BDSP`, con un documento por perfil (`OF-0n.BDSP`) para los dos juegos. Usa tipos `bdsp.*`, con las mismas opciones que los de DS, y la misma autoría.

- **Perfiles:** OF-01 a OF-08, con el mismo estado y las mismas piezas ausentes que en DS. No hay OF-09, OF-10, `inverse` ni `quick-play`: la tabla de tipos y la velocidad del texto están en el programa del juego.
- **Niveles:** la cronología es `BDSP.json`.
- **Comprobación:** `--nds-official-only` y, con una extracción limpia, `--nds-official-real`.

## Batch con perfiles oficiales

La vista «Batch por perfil» de 3DS, Espada/Escudo y DS muestra «Mi biblioteca» y «Oficiales» en el mismo espacio, con pestañas, como la página «Perfiles». Al elegir un perfil en una, la otra queda sin selección. En 3DS, al elegir uno oficial:
- La selección es la del catálogo, de solo lectura, y los complementos se eligen con casillas. Se muestran los avisos de la familia y de los complementos.
- La semilla del lote es nueva si se deja vacía, como en el gestor. «Nuevas semillas» no está disponible: las MT, los tutores y las tiendas Gen7 conservan su semilla registrada (H-01).
- La petición lleva la selección oficial y la versión del catálogo. La guía de cada ROM nombra el perfil, el catálogo, los complementos y la semilla de esa ROM. El motor es el mismo que con un perfil de usuario.
- «Repetir un lote…» de un lote oficial usa el documento, la selección y las semillas del informe, como con cualquier perfil. El informe no registra los complementos, así que la guía de la repetición no los nombra.

## Herramienta de autoría

Los documentos se generan con el runner, nunca con la aplicación:

```
--official-catalog-author <salida> <trabajo> <X> <Y> <OR> <AS> <Sol> <Luna> <US> <UM> [relearner]
--official-catalog-evidence <catálogo> <trabajo> <X> … <UM> [<capturados>]
```

Las dos carpetas son nuevas. Cada título es una extracción limpia, que solo se lee.

Cada versión genera solo los perfiles de `OfficialCatalogAuthoring.Authored` (en `2026.12-of08`, OF-04 y OF-05; en `2026.12-of09`, los diez). Los demás se copian del catálogo del repositorio con su entrada del manifiesto, byte a byte, y la autoría lo comprueba. En los generados comprueba que las operaciones por defecto y su orden no cambian y que solo cambia la configuración de los tipos previstos; las operaciones nuevas solo pueden ser de complementos o variantes, y un perfil nuevo (OF-09, OF-10) no tiene con qué compararse. Se pueden reutilizar con `DR_OFFICIAL_AUTHOR_REUSE`. Al generar un perfil con complementos, se parte del catálogo del repositorio (se acepta el formato 1). Para cada documento:
1. Copia la extracción y aplica el perfil con los editores en orden canónico, con semillas derivadas de una maestra fija.
2. En OF-01 y OF-06, compara los equipos antes y después: cada ranura original conserva especie, forma y nivel, y los movimientos cambian (D-10).
3. Construye el perfil desde el historial.
4. Asigna las identidades deterministas (`OperationId(clave, ranura)`), convierte las semillas en `derived` y aplica la política `per-run`, con fechas y generador fijos.
5. Quita los valores del juego que registran los editores.
6. Falla si un escáner encuentra posibles datos del juego y vuelve a leer el documento con el lector estricto.
7. Lo planifica con `ProfileRunner` en una copia limpia de cada título de su familia: en los suyos, con todas sus operaciones.

Al final escribe el manifiesto y lo carga. Las mismas extracciones dan los mismos bytes. `relearner` incluye `patch.move-relearner` en USUM. Dos variables ayudan durante la autoría: `DR_OFFICIAL_AUTHOR_ONLY` (claves separadas por comas) genera solo esos perfiles y no escribe el manifiesto; `DR_OFFICIAL_AUTHOR_REUSE` toma de esa carpeta los documentos de una ejecución anterior del mismo código y los vuelve a comprobar.

`DR_OFFICIAL_AUTHOR_FULL=1` genera todos los perfiles desde las extracciones, sin copiar ninguno, y exige que los no incluidos en `Authored` salgan con los bytes publicados. El catálogo del repositorio se lee con su propia versión de la aplicación: al subir la versión, siempre es de la anterior.

La evidencia (solo OF-03), sobre copias de los ocho títulos:
- comprueba la selección del catálogo y los tamaños;
- planifica y aplica cada documento en sus títulos;
- comprueba que un documento de un solo título se rechaza en el otro;
- en SM y USUM, comprueba que la plantilla con `CurrentAceLevel` 0 da los mismos bytes que la capturada.

`--official-catalog-manager` aplica los ocho perfiles desde el gestor en X, Rubí Omega, Sol y Ultra Luna, o en los ocho títulos si recibe las ocho extracciones (X, Y, OR, AS, S, M, US, UM). `DR_OFFICIAL_MANAGER_ONLY` limita los perfiles; `DR_OFFICIAL_MANAGER_TITLES`, los títulos; `DR_OFFICIAL_MANAGER_DEFAULT=1` aplica solo la selección por defecto. Para los perfiles con complementos, aplica también cada complemento por separado y todos a la vez si son compatibles.

## Límites

- Ocho perfiles. Los complementos que no son viables quedan descritos más arriba.
- `--official-catalog-only` valida el catálogo real sin juego (lectura, identidades, contenido y selección), y `--profile-manager-only`, los recursos incrustados y la sección con datos sintéticos. La planificación y la aplicación sobre extracciones reales (`--official-catalog-evidence`, `--official-catalog-manager`) quedan fuera del CI. Sin pruebas jugadas ni calibración.
- Un cambio de versión de la aplicación exige volver a generar el catálogo (`catalog-version`).
