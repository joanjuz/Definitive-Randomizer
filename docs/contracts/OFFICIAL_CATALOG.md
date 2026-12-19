# Catálogo de perfiles oficiales (`definitive-randomizer-official-catalog`, versión 1)

Contrato de la aplicación para distribuir perfiles oficiales. No forma parte de [Profile V2](PROFILE_V2.md) ni lo modifica: cada perfil oficial es un documento Profile V2 ordinario, y este manifiesto lo describe, lo protege con su SHA-256 y elige qué documento y qué operaciones corresponden a un proyecto.

**Estado:** el servicio de carga, validación y selección, comprobado con datos sintéticos (`--official-catalog-only`); el catálogo real en `profiles/official/`: OF-03 desde P2.2-C y los otros siete perfiles de Preview 5 desde P2.2-I (`2026.12-of05`), y su distribución dentro de la aplicación con la sección «Oficiales» del gestor de perfiles (P2.2-D). Código: `OfficialCatalog.cs` (`3DS.Progressive.App/Services`) y `ProfileManagerView.cs`.

## Distribución

- Los documentos y el manifiesto `official-profiles.json` son recursos **de solo lectura** de la aplicación. El servicio solo lee: nunca repara, reescribe ni completa un recurso.
- El catálogo va ligado a la versión de la aplicación. Un manifiesto con otra `appVersion` se rechaza (`catalog-version`). Un documento oficial que el catálogo cargado no lista (de otra versión o editado) es un perfil de usuario: `Official(documento)` devuelve `null`.
- La aplicación incrusta `profiles/official/*` byte a byte como recursos (`ThreeDS.Progressive.OfficialCatalog.<archivo>`) y los carga una vez con `OfficialCatalogResources`, que usa `Load(byte[], Func<string, byte[]?>)`. Si la carga falla (huella, versión o formato), la aplicación sigue funcionando: el gestor muestra el motivo en una línea y no ofrece perfiles oficiales.

## Manifiesto

Objeto JSON en UTF-8 (se admite BOM), de 4 MiB como máximo, con propiedades en camelCase. Se rechazan las propiedades desconocidas o repetidas, los tipos incorrectos y los valores obligatorios ausentes, igual que en la lectura estricta de Profile V2.

| Propiedad | Contenido |
| --- | --- |
| `format`, `version` | `definitive-randomizer-official-catalog` y `1`. |
| `catalogVersion` | Versión del catálogo, de 1 a 40 caracteres. |
| `appVersion` | Versión de la aplicación, sin el sufijo `+commit`. |
| `profiles` | Lista de perfiles. |

**Perfil.**

| Propiedad | Contenido |
| --- | --- |
| `key` | `OF-` y dos dígitos. Única en el catálogo. |
| `name` | Nombre, de 1 a 120 caracteres. |
| `families` | Lista de familias (`XY`, `ORAS`, `SM`, `USUM`), sin repetir. |
| `addons` | Complementos del perfil. |

**Familia.**

| Propiedad | Contenido |
| --- | --- |
| `family` | Familia de Profile V2. |
| `status` | `complete` o `reduced`. |
| `missing` | Piezas que faltan en esta familia: vacía en `complete` y no vacía en `reduced`. |
| `documents` | Documentos de la familia. |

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
| SM | Un solo documento. |
| XY | Dos documentos si y solo si alguno lleva `patch.player-level-caps` o `patch.persistent-items`. Un documento con esos tipos sirve a un solo título. |
| ORAS | `patch.rare-candy` solo en el documento de Rubí Omega. Se separa en dos solo si lo lleva. |

**Título del proyecto.** Se lee el Title ID de la cabecera NCCH del proyecto (`ncchheader.bin`, `HeaderNCCH0.bin` o `HeaderNCCH.bin`, excluido el contenedor NCSD), como hacen los instaladores. Los títulos reconocidos son X/Y, Rubí Omega/Zafiro Alfa y Ultra Sol/Ultra Luna. Sol y Luna no necesitan título porque tienen un solo documento.

## Complementos y variantes

- Un **complemento independiente** añade operaciones del documento que no están en la selección por defecto.
- Un complemento que **reconfigura una operación** usa variantes precompuestas. La base está en `default`; cada opción es otra operación del documento con su combinación de complementos, y la base y todas sus opciones son incompatibles entre sí en `conflicts`, al menos en un sentido (`variant-not-exclusive`). Las opciones no están en `default` ni son operaciones independientes; cada combinación aparece una sola vez (`variant-invalid`).
- Cada complemento que se aplica a una familia tiene operaciones en todos sus documentos (`addon-invalid`).
- La selección por defecto, y la de cada complemento por separado, deben ser selecciones válidas del documento (`ProfileV2.SelectionProblem`), o el catálogo se rechaza (`selection-invalid`).

## Selección

`Select(clave, proyecto, complementos)`, o con la familia y el Title ID explícitos:

1. Perfil y familia (`profile-unknown`, `family-unsupported`).
2. Documento. Si la familia tiene uno solo, se usa aunque no se conozca el título. Si tiene varios, se exige el título (`title-unknown`). Un título de otra familia siempre se rechaza (`title-mismatch`).
3. Complementos conocidos, aplicables a la familia y compatibles entre sí (`addon-unknown`, `addon-inapplicable`, `addons-conflict`).
4. Se parte de `default` y se añaden las operaciones independientes de los complementos elegidos. En cada variante con algún complemento elegido, la opción con exactamente esa combinación sustituye a la base (`variant-missing` si no existe).
5. Se comprueba con `ProfileV2.SelectionProblem` (`selection-invalid`).

El resultado es el documento, las identidades seleccionadas en el orden del documento, los complementos y los avisos. Si la familia es `reduced`, el primer aviso nombra sus piezas ausentes. La selección se aplica con `ProfileRunner` o `ProfileBatch` como cualquier selección parcial: no hay otro motor y el informe la declara como cobertura `partial`.

## Perfiles incluidos

`profiles/official/` contiene el manifiesto del catálogo `2026.12-of05` y los documentos de ocho perfiles, para la versión de la aplicación del manifiesto. OF-09 y OF-10 (tabla de tipos inversa) quedan fuera hasta la prueba jugable de la tabla de tipos. El catálogo solo publica la selección por defecto: todavía no hay complementos ni variantes.

| Perfil | XY | ORAS | SM | USUM |
| --- | --- | --- | --- | --- |
| OF-01 Vanilla Plus | X, Y | OR, AS | 1 · `reduced` | US, UM |
| OF-02 Classic Randomizer | 1 | 1 | 1 | US, UM |
| OF-03 Definitive Progressive | X, Y | OR, AS | 1 | US, UM |
| OF-04 Progressive Nuzlocke | X, Y | OR, AS · `reduced` | 1 · `reduced` | US, UM |
| OF-05 Hardcore Nuzlocke | X, Y | OR, AS · `reduced` | 1 · `reduced` | US, UM |
| OF-06 Competitive Challenge | X, Y | OR, AS | 1 | US, UM |
| OF-07 Chaos Randomizer | 1 | 1 | 1 | US, UM |
| OF-08 Metronome Challenge | 1 | 1 | 1 | US, UM |

«X, Y» y «OR, AS» indican un documento por título (`OF-0n.XY.X`, `OF-0n.XY.Y`, `OF-0n.ORAS.OR`, `OF-0n.ORAS.AS`); «1», un documento para la familia (`OF-0n.XY`, `OF-0n.ORAS`, `OF-0n.SM`). Se separan por título los perfiles con piezas de un título: Persistent Items o Player Level Caps en X/Y y el caramelo infinito de Rubí Omega. USUM siempre tiene un documento por título. Las familias `reduced` nombran lo que les falta:

- OF-01 en SM: Persistent Items, Caramelo Raro reutilizable e intercambios que aceptan cualquier Pokémon.
- OF-04 y OF-05 en ORAS: Player Level Caps.
- OF-04 y OF-05 en SM: Player Level Caps, Persistent Items y Caramelo Raro reutilizable.

Cada documento solo lleva configuración, identidades, huellas (SHA-256) y posiciones; ningún byte, texto ni tabla del juego. Por eso:
- Pickup no lleva `Rates` ni `Rows`: se conservan las probabilidades del proyecto.
- La plantilla de entrenadores de SM y USUM lleva `CurrentAceLevel` 0: el motor lee el as del juego.
- En USUM, `statics.totem-level-caps` lleva una sola regla, la de calibración P2.2-F. El resto de tótems y Ultra Necrozma conservan su nivel.
- En USUM, `patch.player-level-caps` repite su tabla de hitos en `Parameters.Flags`. Es la tabla de Progressive, no datos del juego: el escáner la acepta solo si coincide con `Settings.Table`.
- Quedan fuera las clases de entrenador de X/Y: sobre un juego limpio no cambian nada.
- Al documento de Zafiro Alfa no le pasa nada si se aplica a Rubí Omega (da Rubí Omega sin caramelo). La selección por título del catálogo es la que lo impide.

OF-03 conserva sus documentos y huellas de `2026.12-of04` (su `generator` sigue siendo `2026.12-of04`). Desde esa versión (calibración P2.2-F, Estándar):
- Los tramos de BST desde el nivel 31 son más bajos, en salvajes y entrenadores.
- Level Up Moves lleva `Settings.PowerCaps` con la tabla Estándar de Progressive Move Power.
- La plantilla de entrenadores de SM y USUM activa `LevelCaps.StoryGuard`.
- En X, Y, Rubí Omega y Zafiro Alfa, el alcance de `field-items.randomize` deja fuera las posiciones con Caramelo Raro, que se conservan.

OF-04 (curva Suave) y OF-05 (curva Exigente) son OF-03 con los seis tramos de BST, la tabla de Move Power (entrenadores y `PowerCaps` de Level Up), la potencia de curva de X/Y y la distancia con los entrenadores anteriores de su curva, la guardia de historia Gen7 y estos cambios:
- Player Level Caps en X/Y y USUM, en el bloque de calidad de vida (antes de todo lo aleatorio) y sincronizado con los topes que usará el motor de entrenadores, leídos del juego limpio. Detrás de los entrenadores, su precondición sobre `static.crr` en X/Y registraría los CRO de los regalos y estáticos aleatorios y otra semilla la rompería.
- Catch Zones en X/Y y ORAS.
- OF-04: experiencia al 150 %; movimientos mejorados y Smart Items solo en jefes; sin seis Pokémon obligatorios.
- OF-05: IV e IA máximos, seis Pokémon, movimientos, objetos (calidad competitiva) y estadísticas mejorados en todas las categorías, evolución completa desde el nivel 35, niveles +10 % y, en Gen6, tiendas sin Cápsula Habilidad. El último tramo de BST es 51–100 con 500–720: el editor no tiene un séptimo tramo para dejar libre el BST desde el nivel 60.

OF-01 y OF-06 mantienen las especies de los entrenadores (`CHK_RandomPKM=0`, con «Megaevoluciones de historia» desactivado en Gen6) y solo cambian movimientos, objetos y estadísticas. En USUM el motor deja siempre un solo Pokémon en el primer combate de Hau.

En Sol/Luna y Ultra Sol/Ultra Luna, las MT, los tutores y las tiendas de OF-02 y OF-07 conservan la semilla registrada (H-01): esa parte sale igual en cada ejecución. El manifiesto no tiene avisos para la selección por defecto, así que lo dice la descripción del documento.

## Sección «Oficiales» del gestor

El gestor de perfiles muestra, encima de la biblioteca, los perfiles del catálogo para la familia del proyecto abierto. Para cada uno elige el documento con `Select` y el Title ID de la cabecera NCCH (`TitleIdOf`). Si la familia tiene un documento por título y el título no se identifica, el perfil aparece como no disponible, con el motivo.

- **Solo lectura (D-11).** Un perfil oficial se abre en el mismo panel que los perfiles de usuario, pero sin editar, guardar, reemplazar ni retirar, y sin marcar operaciones sueltas. La selección la fijan la selección por defecto y los complementos.
- **Lo que se muestra:** nombre, descripción, documento y título; estado `complete` o `reduced`, con las piezas ausentes como primer aviso; operaciones; complementos con lo que añaden, sus variantes, sus conflictos y sus avisos. Una combinación incompatible se rechaza con su código y la selección no cambia.
- **Ejecutar.** Planificar y aplicar siguen el mismo camino que un perfil de usuario (`ProfileRunner`): no hay una ruta de ejecución propia. Cada ejecución sortea una semilla maestra nueva (D-02), que aparece en el plan y queda en el historial con la aplicación (`HistoryApplication.Master`).
- **Duplicar para editar (D-11).** `ProfileV2.Duplicate` crea una copia con identidad nueva, el nombre con «(copia)» y `provenance.duplicatedFrom` igual a la identidad oficial. Se guarda en la biblioteca del usuario, donde es un perfil de usuario: `Official(copia)` devuelve `null`.
- **Otra versión (D-12).** Si el catálogo no corresponde a la versión de la aplicación, la sección lo dice en una línea y no ofrece nada que ejecutar.

## Herramienta de autoría

Los documentos se generan con el runner, nunca con la aplicación:

```
--official-catalog-author <salida> <trabajo> <X> <Y> <OR> <AS> <Sol> <Luna> <US> <UM> [relearner]
--official-catalog-evidence <catálogo> <trabajo> <X> … <UM> [<capturados>]
```

Las dos carpetas son nuevas. Cada título es una extracción limpia, que solo se lee.

OF-03 está congelado: la autoría copia sus documentos y su entrada del catálogo del repositorio, byte a byte. Para cada documento de los demás perfiles:
1. Copia la extracción y aplica el perfil con los editores en orden canónico, con semillas derivadas de una maestra fija.
2. En OF-01 y OF-06, compara los equipos antes y después: cada ranura original conserva especie, forma y nivel, y los movimientos cambian (D-10).
3. Construye el perfil desde el historial.
4. Asigna las identidades deterministas (`OperationId(clave, ranura)`), convierte las semillas en `derived` y aplica la política `per-run`, con fechas y generador fijos.
5. Quita los valores del juego que registran los editores.
6. Falla si un escáner encuentra posibles datos del juego y vuelve a leer el documento con el lector estricto.
7. Lo planifica con `ProfileRunner` en una copia limpia de cada título de su familia: en los suyos, con todas sus operaciones.

Al final escribe el manifiesto y lo carga. Las mismas extracciones dan los mismos bytes. `relearner` incluye `patch.move-relearner` en USUM. Dos variables ayudan durante la autoría: `DR_OFFICIAL_AUTHOR_ONLY` (claves separadas por comas) genera solo esos perfiles y no escribe el manifiesto; `DR_OFFICIAL_AUTHOR_REUSE` toma de esa carpeta los documentos de una ejecución anterior del mismo código y los vuelve a comprobar.

La evidencia (solo OF-03), sobre copias de los ocho títulos:
- comprueba la selección del catálogo y los tamaños;
- planifica y aplica cada documento en sus títulos;
- comprueba que un documento de un solo título se rechaza en el otro;
- en SM y USUM, comprueba que la plantilla con `CurrentAceLevel` 0 da los mismos bytes que la capturada.

`--official-catalog-manager` aplica los ocho perfiles desde el gestor en X, Rubí Omega, Sol y Ultra Luna.

## Límites

- Ocho perfiles, solo con la selección por defecto: los complementos y las variantes llegan después. Batch todavía no ofrece los perfiles oficiales: se ejecutan desde el gestor.
- `--official-catalog-only` valida el catálogo real sin juego (lectura, identidades, contenido y selección), y `--profile-manager-only`, los recursos incrustados y la sección con datos sintéticos. La planificación y la aplicación sobre extracciones reales (`--official-catalog-evidence`, `--official-catalog-manager`) quedan fuera del CI. Sin pruebas jugadas ni calibración.
- Un cambio de versión de la aplicación exige volver a generar el catálogo (`catalog-version`).
