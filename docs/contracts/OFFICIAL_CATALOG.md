# Catálogo de perfiles oficiales (`definitive-randomizer-official-catalog`, versión 1)

Contrato de la aplicación para distribuir perfiles oficiales. No forma parte de [Profile V2](PROFILE_V2.md) ni lo modifica: cada perfil oficial es un documento Profile V2 ordinario, y este manifiesto lo describe, lo protege con su SHA-256 y elige qué documento y qué operaciones corresponden a un proyecto.

**Estado:** el servicio de carga, validación y selección, comprobado con datos sintéticos (`--official-catalog-only`); el primer catálogo real, OF-03, en `profiles/official/` (P2.2-C), y su distribución dentro de la aplicación con la sección «Oficiales» del gestor de perfiles (P2.2-D). Código: `OfficialCatalog.cs` (`3DS.Progressive.App/Services`) y `ProfileManagerView.cs`.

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

`profiles/official/` contiene el manifiesto y siete documentos de **OF-03 Definitive Progressive**, para la versión de la aplicación del manifiesto:

| Familia | Documentos | Títulos | Estado |
| --- | --- | --- | --- |
| XY | `OF-03.XY.X`, `OF-03.XY.Y` | X, Y (Persistent Items) | `complete` |
| ORAS | `OF-03.ORAS.OR`, `OF-03.ORAS.AS` | Rubí Omega (con caramelo infinito), Zafiro Alfa | `complete` |
| SM | `OF-03.SM` | Sol y Luna | `complete` |
| USUM | `OF-03.USUM.US`, `OF-03.USUM.UM` | Ultra Sol, Ultra Luna | `complete` |

Cada documento solo lleva configuración, identidades, huellas (SHA-256) y posiciones; ningún byte, texto ni tabla del juego. Por eso:
- Pickup no lleva `Rates` ni `Rows`: se conservan las probabilidades del proyecto.
- La plantilla de entrenadores de SM y USUM lleva `CurrentAceLevel` 0: el motor lee el as del juego.
- En USUM, `statics.totem-level-caps` lleva una sola regla, la de calibración P2.2-F. El resto de tótems y Ultra Necrozma conservan su nivel.
- Desde `2026.12-of04` (calibración P2.2-F, Estándar):
  - Los tramos de BST desde el nivel 31 son más bajos, en salvajes y entrenadores.
  - Level Up Moves lleva `Settings.PowerCaps` con la tabla Estándar de Progressive Move Power.
  - La plantilla de entrenadores de SM y USUM activa `LevelCaps.StoryGuard`.
  - En X, Y, Rubí Omega y Zafiro Alfa, el alcance de `field-items.randomize` deja fuera las posiciones con Caramelo Raro, que se conservan.
- Quedan fuera las clases de entrenador de X/Y: sobre un juego limpio no cambian nada.
- Al documento de Zafiro Alfa no le pasa nada si se aplica a Rubí Omega (da Rubí Omega sin caramelo). La selección por título del catálogo es la que lo impide.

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

La autoría, para cada documento:
1. Copia la extracción y aplica OF-03 con los editores en orden canónico, con semillas derivadas de una maestra fija.
2. Construye el perfil desde el historial.
3. Asigna las identidades deterministas (`OperationId(OF-03, ranura)`), convierte las semillas en `derived` y aplica la política `per-run`, con fechas y generador fijos.
4. Quita los valores del juego que registran los editores.
5. Falla si un escáner encuentra posibles datos del juego, vuelve a leer el documento con el lector estricto y escribe el manifiesto.

Las mismas extracciones dan los mismos bytes. `relearner` incluye `patch.move-relearner` en USUM.

La evidencia, sobre copias de los ocho títulos:
- comprueba la selección del catálogo y los tamaños;
- planifica y aplica cada documento en sus títulos;
- comprueba que un documento de un solo título se rechaza en el otro;
- en SM y USUM, comprueba que la plantilla con `CurrentAceLevel` 0 da los mismos bytes que la capturada.

## Límites

- Solo OF-03. Batch todavía no ofrece los perfiles oficiales: se ejecutan desde el gestor.
- `--official-catalog-only` valida el catálogo real sin juego (lectura, identidades, contenido y selección), y `--profile-manager-only`, los recursos incrustados y la sección con datos sintéticos. La planificación y la aplicación sobre extracciones reales (`--official-catalog-evidence`, `--official-catalog-manager`) quedan fuera del CI. Sin pruebas jugadas ni calibración.
- Un cambio de versión de la aplicación exige volver a generar el catálogo (`catalog-version`).
