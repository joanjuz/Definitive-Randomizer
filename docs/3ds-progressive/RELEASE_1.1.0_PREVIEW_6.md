# Definitive Randomizer v1.1.0-preview.6 — acceso anticipado

@DISTRIBUTION_STATUS@

Versión del paquete: **1.1.0-preview.6**. Commit exacto compilado: `@BUILD_COMMIT@`. `VERSION.txt` y `BUILD_PROVENANCE.json` identifican la misma compilación.

@DISTRIBUTION_METADATA@

Versión de **acceso anticipado**. Incluye todo lo de la [1.1.0-preview.5](RELEASE_1.1.0_PREVIEW_5.md) y, por tanto, lo de las versiones anteriores y de la estable 1.0.0. Añade los combates inversos y corrige varios puntos de los perfiles oficiales. Si buscas la versión más probada, usa la 1.0.0 ([LINEAS_DE_VERSION.md](LINEAS_DE_VERSION.md)).

## Novedades de la preview.6

Todo es para Nintendo 3DS: X/Y, Rubí Omega/Zafiro Alfa, Sol/Luna y Ultra Sol/Ultra Luna. Ninguna de estas novedades se ha probado todavía en el juego. La columna **Evidencia** indica cómo se ha comprobado cada una.

| Función | Evidencia |
| --- | --- |
| **Combates inversos:** perfiles OF-09 y OF-10 y complemento «Combates inversos» en los ocho perfiles anteriores (catálogo `2026.12-of09`) | Aplicados desde el gestor sobre copias de extracciones reales y revisados archivo por archivo: tabla de tipos invertida y módulos del juego coherentes. |
| **OF-03 en Ultra Sol/Ultra Luna:** los límites de nivel ya se pueden combinar con las MT, los tutores y las tiendas aleatorias | Variantes precompuestas para esa combinación, planificadas y aplicadas en copias reales. |
| **Límites de nivel de OF-03** en Ultra Sol/Ultra Luna con la regla de OF-04: la prueba de Mina ya no sube el límite de los jefes siguientes | Pruebas automáticas y documentos regenerados con extracciones reales. |
| **Salvajes de Sol/Luna y Ultra Sol/Ultra Luna:** la forma sorteada también respeta el rango de BST de su nivel (Rotom, Floette…) | Pruebas automáticas y medición sobre copias reales. |
| **Cronología de Sol/Luna:** toda la visita al Paraíso Æther cuenta después de Denio para escalar a los entrenadores | Comprobación con los datos de Sol y Luna. |
| **Guía de niveles del Batch:** cada ROM indica su propia semilla | Pruebas automáticas. |

### Combates inversos

La tabla de tipos se invierte: las inmunidades y las resistencias pasan a ser superefectivas, y lo superefectivo pasa a ser poco eficaz.

| Perfil | Para quién |
| --- | --- |
| **OF-09 Inverse Vanilla** | La aventura original de Vanilla Plus, con combates inversos. |
| **OF-10 Inverse Chaos** | Chaos Randomizer con combates inversos. |

Además, el complemento **Combates inversos** está disponible en OF-01 a OF-08. En X/Y y Rubí Omega/Zafiro Alfa, la aplicación también actualiza la tabla de integridad de los módulos (`static.crr`) junto con el módulo de combate.

### Salvajes y formas

La opción **«BST progresivo también en la forma»** del editor de encuentros de Sol/Luna y Ultra Sol/Ultra Luna vuelve a sortear la forma si su BST se sale del rango del nivel. Los perfiles oficiales la activan. Viene desactivada por defecto, así que los historiales y perfiles anteriores dan el mismo resultado que antes. La forma eterna de Floette puede seguir saliendo en los niveles cuyo rango la admite.

## Riesgos y limitaciones

- **Combates inversos:** los movimientos y objetos «inteligentes» de los entrenadores se siguen eligiendo con la tabla de tipos normal, así que con la inversa no optimizan.
- **Los perfiles oficiales van ligados a esta versión.** Un documento oficial de una versión anterior se trata como un perfil de usuario.
- **Cambios en los resultados:** OF-03, OF-04, OF-05 y OF-06 dan salvajes distintos a los de la preview.5 en Sol/Luna y Ultra Sol/Ultra Luna, y los entrenadores del Paraíso Æther de Sol/Luna cambian de nivel. Si repites una semilla de la preview.5 con un perfil de esta versión, el resultado no será igual.
- **En Sol/Luna y Ultra Sol/Ultra Luna**, las MT, los tutores y las tiendas aleatorias conservan la semilla registrada en el perfil: esa parte sale igual en cada ejecución.
- **En esos mismos juegos, deshacer** una aplicación completa no siempre es posible desde el gestor, porque no quedan todos los puntos de restauración. Trabaja con una copia.
- Los perfiles oficiales no incluyen Nintendo DS ni Espada/Escudo.
- Siguen vigentes las limitaciones de la preview.5 que no se mencionan aquí. Consulta también [LIMITACIONES_ESTABLE.md](LIMITACIONES_ESTABLE.md).
- Trabaja siempre con copias y respalda tus partidas.

@DISTRIBUTION_WORKFLOW@
