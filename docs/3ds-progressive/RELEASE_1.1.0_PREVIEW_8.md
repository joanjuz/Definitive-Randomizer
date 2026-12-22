# Definitive Randomizer v1.1.0-preview.8 — acceso anticipado

@DISTRIBUTION_STATUS@

Versión del paquete: **1.1.0-preview.8**. Commit exacto compilado: `@BUILD_COMMIT@`. `VERSION.txt` y `BUILD_PROVENANCE.json` identifican la misma compilación.

@DISTRIBUTION_METADATA@

Versión de **acceso anticipado**. Incluye todo lo de la [1.1.0-preview.7](RELEASE_1.1.0_PREVIEW_7.md) y, por tanto, lo de las versiones anteriores y de la estable 1.0.0. Si buscas la versión más probada, usa la 1.0.0 ([LINEAS_DE_VERSION.md](LINEAS_DE_VERSION.md)).

## Novedades de la preview.8

Los perfiles se han comprobado aplicándolos a extracciones reales de Espada y Escudo 1.3.2 y revisando los mods generados archivo por archivo. **Todavía no se han probado en el juego.**

### Perfiles oficiales de Espada y Escudo

En **Perfiles › Oficiales** y en **Batch ROM Builder** hay ocho perfiles listos para usar, los mismos en las dos ediciones:

| Perfil | Qué hace en Espada y Escudo |
| --- | --- |
| Vanilla Plus (OF-01) | La aventura original, sin evolución por intercambio, con intercambios que aceptan cualquier Pokémon y mejores movimientos para los líderes. No cambia especies. |
| Classic Randomizer (OF-02) | Especies aleatorias de BST similar en salvajes, estáticos, regalos, intercambios, incursiones y entrenadores, con objetos y MT del suelo. |
| Definitive Progressive (OF-03) | BST, niveles y potencia de movimientos que crecen con la historia. |
| Progressive Nuzlocke (OF-04) | Curva suave, límites de nivel iguales a los de los jefes y experiencia al 150 %. |
| Hardcore Nuzlocke (OF-05) | Curva exigente, entrenadores un 10 % más fuertes y límites de nivel. |
| Competitive Challenge (OF-06) | Entrenadores con sus especies originales y nivel competitivo; salvajes progresivos. |
| Chaos Randomizer (OF-07) | Todo aleatorio, con las protecciones de la historia. |
| Metronome Challenge (OF-08) | Todos los movimientos son Metrónomo. |

- Cada perfil muestra qué piezas le faltan respecto a 3DS y sus **complementos**: sin afecto, entrenadores sin Dinamax, incursiones, Aventuras Dinamax, límites de nivel y otros según el perfil.
- Los perfiles oficiales son de solo lectura. **Duplicar para editar** guarda en tu biblioteca una copia con lo que hayas elegido.
- La misma semilla maestra, con el mismo perfil y los mismos complementos, da el mismo mod.

### Correcciones

- **Perfiles de Espada y Escudo:** en la preview.7, elegir un segundo perfil o pulsar «Planificar» fallaba y no se podía aplicar ningún perfil desde esa página. Ya funciona.
- Los perfiles que incluyen opciones del módulo de ejecución ya no fallan con algunas semillas maestras.
- El pie de la ventana muestra la versión real de la aplicación.

## Riesgos y limitaciones

- **OF-04 y OF-05 usan el módulo de ejecución PokeFeur:** el mod se exporta solo para Ryujinx y su configuración se copia aparte a la SD. Para Atmosphère, elige el complemento **Sin módulo de ejecución**, que quita los límites de nivel del jugador y los cambios de experiencia.
- Faltan en Espada y Escudo: potencia progresiva en los movimientos por nivel, objetos persistentes, Caramelo Raro reutilizable y eclosión rápida. Por eso OF-01, OF-03, OF-04 y OF-05 aparecen como «reducido».
- Los combates inversos (OF-09 y OF-10) no están disponibles en Espada y Escudo.
- Los intercambios abiertos y la opción sin afecto son parches del ejecutable para la versión 1.3.2, sin probar todavía en el juego.
- Los perfiles oficiales de 3DS no cambian respecto a la preview.6. Nintendo DS sigue sin perfiles oficiales.
- Siguen vigentes las limitaciones de la preview.7 que no se mencionan aquí. Consulta también [LIMITACIONES_ESTABLE.md](LIMITACIONES_ESTABLE.md).
- Trabaja siempre con copias y respalda tus partidas.

@DISTRIBUTION_WORKFLOW@
