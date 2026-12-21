# Definitive Randomizer v1.1.0-preview.7 — acceso anticipado

@DISTRIBUTION_STATUS@

Versión del paquete: **1.1.0-preview.7**. Commit exacto compilado: `@BUILD_COMMIT@`. `VERSION.txt` y `BUILD_PROVENANCE.json` identifican la misma compilación.

@DISTRIBUTION_METADATA@

Versión de **acceso anticipado**. Incluye todo lo de la [1.1.0-preview.6](RELEASE_1.1.0_PREVIEW_6.md) y, por tanto, lo de las versiones anteriores y de la estable 1.0.0. Esta versión se centra en **Espada y Escudo**. Si buscas la versión más probada, usa la 1.0.0 ([LINEAS_DE_VERSION.md](LINEAS_DE_VERSION.md)).

## Novedades de la preview.7

Ninguna de estas novedades se ha probado todavía en el juego. Se han comprobado con pruebas automáticas y revisando, archivo por archivo, mods exportados desde extracciones reales de Espada y Escudo 1.3.2.

### Espada y Escudo con las mismas herramientas que 3DS

- Los editores de Espada y Escudo tienen el mismo aspecto y las mismas opciones que los de 3DS: BST progresivo, escalado de entrenadores, potencia progresiva de movimientos, límites de nivel y experiencia, MT del suelo aleatorias y combate sorpresa dentro de Encuentros.
- **Perfiles**, **Batch** y receta global como en 3DS: lo que aplicas queda en el historial y se puede reproducir con su semilla.
- En el gestor de perfiles de todas las plataformas, **Mi biblioteca** y **Oficiales** son ahora dos pestañas del mismo tamaño.

### Opciones nuevas de Espada y Escudo

| Opción | Dónde |
| --- | --- |
| Recompensas de incursiones aleatorias, con opción de quitar los caramelos de experiencia | Incursiones |
| Nivel de los salvajes en porcentaje | Encuentros |
| Evoluciones por amistad y especiales convertidas en evolución por nivel | Evoluciones |
| Aventuras Dinamax aleatorias, con BST similar | Incursiones |
| Naturalezas y EV aleatorios de los entrenadores | Entrenadores |
| Quitar Gigamax y Dinamax a los entrenadores | Entrenadores |
| **Quitar la mecánica de afecto** en combate: sin aguantar con 1 PS, curarse, esquivar ni críticos por amistad | Entrenadores |
| **Intercambios que aceptan cualquier Pokémon** (los huevos se siguen rechazando) | Intercambios |

Las dos últimas añaden un parche pequeño del ejecutable (`<BuildId>.ips`) al mod:

- en Ryujinx va en la carpeta `exefs` del mod;
- en Atmosphère va en `atmosphere/exefs_patches/DefinitiveRandomizer/`.

Solo funcionan con la versión 1.3.2 del juego. En otra versión, la opción no se aplica.

## Riesgos y limitaciones

- **Intercambios:** los diálogos siguen nombrando la especie original, aunque se acepte cualquiera. Los intercambios de los DLC no cambian.
- **Afecto e intercambios:** son parches del ejecutable sin probar todavía en el juego. Si notas algo raro, quita el `.ips` del mod y comprueba si se repite.
- Los perfiles oficiales siguen sin incluir Nintendo DS ni Espada/Escudo, y siguen siendo los de la preview.6 (catálogo `2026.12-of09`), ahora ligados a esta versión.
- Siguen vigentes las limitaciones de la preview.6 que no se mencionan aquí. Consulta también [LIMITACIONES_ESTABLE.md](LIMITACIONES_ESTABLE.md).
- Trabaja siempre con copias y respalda tus partidas.

@DISTRIBUTION_WORKFLOW@
