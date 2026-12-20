# Definitive Randomizer v1.1.0-preview.5 — acceso anticipado

@DISTRIBUTION_STATUS@

Versión del paquete: **1.1.0-preview.5**. Commit exacto compilado: `@BUILD_COMMIT@`. `VERSION.txt` y `BUILD_PROVENANCE.json` identifican la misma compilación.

@DISTRIBUTION_METADATA@

Versión de **acceso anticipado**. Contiene todo lo de la [1.1.0-preview.4](RELEASE_1.1.0_PREVIEW_4.md) (y, por tanto, de las anteriores y de la estable 1.0.0), más el sistema de perfiles y el catálogo de perfiles oficiales (PR #162–#211 y el PR de cierre de esta versión). Si buscas la versión más probada, usa la 1.0.0 ([LINEAS_DE_VERSION.md](LINEAS_DE_VERSION.md)).

## Novedades de la preview.5

Todo lo de esta tabla es para Nintendo 3DS: X/Y, Rubí Omega/Zafiro Alfa, Sol/Luna y Ultra Sol/Ultra Luna. La columna **Evidencia** separa lo comprobado jugando de lo comprobado con pruebas automáticas y con copias de extracciones reales.

| Función | Evidencia |
| --- | --- |
| **Ocho perfiles oficiales**, listos para aplicar (catálogo `2026.12-of08`) | Aplicados desde el gestor en los ocho títulos con extracciones reales. La prueba en juego del catálogo anterior se superó; los ajustes finales de OF-04 y OF-05 (más abajo) no se han jugado. |
| **Complementos** de los perfiles oficiales | Aplicados en copias reales de cuatro títulos (X, Rubí Omega, Sol y Ultra Luna) y prueba en juego superada. |
| **Gestor de perfiles** (PR #198, #205) | Validado a mano por el propietario. |
| **Batch desde un perfil**, también oficial (PR #199, #210) | Validado a mano por el propietario y con una generación real de dos ROMs. |
| **Guía de niveles** `level-caps.txt` (PR #207) | Comparada con los datos guardados en copias reales y prueba en juego superada. |
| **Profile V2 e historial ampliado** (PR #162–#167, #179–#200) | Pruebas automáticas, copias reales y ROMs aceptadas en juego en Y, Rubí Omega y Ultra Luna. |
| **Semillas reproducibles** (PR #168, #172–#175) | Comprobación binaria con copias reales y prueba en juego superada en Y y Ultra Luna. |
| **Integridad preventiva de los módulos del juego** y zonas de captura de X/Y (PR #169–#171, #177) | Prueba en juego superada en Y y Ultra Luna. |

### Perfiles oficiales

En **Perfiles → Oficiales**. Son de solo lectura, usan una semilla nueva en cada aplicación y se pueden copiar con «Duplicar para editar».

| Perfil | Para quién |
| --- | --- |
| **OF-01 Vanilla Plus** | La aventura original con mejoras de calidad de vida. |
| **OF-02 Classic Randomizer** | El randomizer clásico, con especies de fuerza parecida. |
| **OF-03 Definitive Progressive** | Randomización que crece con la historia. Es el punto de partida recomendado. |
| **OF-04 Progressive Nuzlocke** | OF-03 con la curva Suave y reglas pensadas para Nuzlocke. |
| **OF-05 Hardcore Nuzlocke** | OF-03 con la curva Exigente y rivales al máximo. |
| **OF-06 Competitive Challenge** | Entrenadores con sus especies y equipos de nivel competitivo. |
| **OF-07 Chaos Randomizer** | Todo aleatorio. |
| **OF-08 Metronome Challenge** | Todos los movimientos son Metrónomo. |

No todas las mecánicas existen en todos los juegos. El gestor muestra qué falta en el tuyo antes de aplicar.

**Complementos.** OF-01, OF-02, OF-03 y OF-06 admiten opciones añadidas, como Catch Zones, Shiny Boost, calidad de vida o límites de nivel, según el juego. El gestor impide marcar juntas las incompatibles.

### Ajustes finales de OF-04 y OF-05

- **OF-05:** los niveles 31–40 son más suaves. El BST de salvajes y entrenadores va de 340 a 510 (antes, de 380 a 550), así que la dificultad sube de forma más regular entre los niveles 20 y 50.
- **OF-04 en Ultra Sol/Ultra Luna:** el límite de nivel de una prueba ya no supera el del jefe siguiente. Desde Ultra Necrozma hasta el final, el límite es 60; antes llegaba a 66 y quedaba por encima de los jefes. Los límites de los jefes siguen siendo los del juego original.

### Batch y guía de niveles

**Batch ROM Builder → Desde un perfil** genera varias ROMs distintas con un perfil oficial, con sus complementos o con un perfil tuyo. Cada ROM tiene su semilla y su guía, `<rom>_level-caps.txt`, con los niveles de los jefes, los límites de nivel, la semilla del lote y el número de ROM. Al aplicar un perfil a un proyecto, la guía se guarda como `level-caps.txt`.

### Semillas y perfiles propios

Un perfil se crea desde cero, desde el historial o importando recetas anteriores: Global Template, perfiles compartibles y recetas exportadas. Puedes repetir un resultado con su semilla o pedir otro con las mismas reglas. La aplicación avisa cuando algo no se puede reproducir con exactitud.

## Riesgos y limitaciones

- **Los perfiles oficiales van ligados a esta versión.** Un documento oficial de otra versión se trata como un perfil de usuario.
- **OF-04 y OF-05 no tienen límites de nivel** en Rubí Omega/Zafiro Alfa ni en Sol/Luna: esa mecánica no existe en esos juegos.
- **En Sol/Luna y Ultra Sol/Ultra Luna**, las MT, los tutores y las tiendas aleatorias conservan la semilla registrada en el perfil: esa parte sale igual en cada ejecución.
- **En esos mismos juegos, deshacer** una aplicación completa no siempre es posible desde el gestor, porque no quedan todos los puntos de restauración. Trabaja con una copia.
- **OF-03 en Ultra Sol/Ultra Luna** no permite combinar los límites de nivel con las MT, los tutores y las tiendas aleatorias.
- **Salvajes de Sol/Luna y Ultra Sol/Ultra Luna:** alrededor del 0,1 % queda por encima del rango de BST de su nivel, porque la forma se sortea después de elegir la especie.
- La tabla de tipos inversa no tiene perfil oficial todavía.
- Los perfiles oficiales no incluyen Nintendo DS ni Espada/Escudo.
- Siguen vigentes las limitaciones de la preview.4, salvo la semilla de Batch en Sol/Luna y Ultra Sol/Ultra Luna: con un perfil, cada ROM tiene su semilla registrada. Consulta también [LIMITACIONES_ESTABLE.md](LIMITACIONES_ESTABLE.md).
- Trabaja siempre con copias y respalda tus partidas.

@DISTRIBUTION_WORKFLOW@
