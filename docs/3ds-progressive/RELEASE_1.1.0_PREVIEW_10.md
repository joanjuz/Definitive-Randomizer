# Definitive Randomizer v1.1.0-preview.10 — acceso anticipado

@DISTRIBUTION_STATUS@

Versión del paquete: **1.1.0-preview.10**. Commit exacto compilado: `@BUILD_COMMIT@`. `VERSION.txt` y `BUILD_PROVENANCE.json` identifican la misma compilación.

@DISTRIBUTION_METADATA@

Versión de **acceso anticipado**. Incluye todo lo de la [1.1.0-preview.9](RELEASE_1.1.0_PREVIEW_9.md) y, por tanto, lo de las versiones anteriores y de la estable 1.0.0. Si buscas la versión más probada, usa la 1.0.0 ([LINEAS_DE_VERSION.md](LINEAS_DE_VERSION.md)).

## Novedades de la preview.10

Se han comprobado con juegos reales, revisando los archivos generados. **Todavía no se han probado en el juego.**

### Nintendo DS: opciones de Universal Pokémon Randomizer

Para Diamante, Platino, HeartGold, Negro, Blanco y Blanco 2. Todas están apagadas por defecto. La lista completa está en [NDS_FASE11_UPR_AJUSTES.md](NDS_FASE11_UPR_AJUSTES.md).

- **Ajustes del juego:** combates inversos y otras tablas de tipos, eclosión rápida, Caramelo Raro barato, precios equilibrados y más.
- **Pokémon, movimientos y evoluciones:** habilidades sin utilidad excluidas, dos habilidades aseguradas, categoría aleatoria de los movimientos, evoluciones más fáciles y otras reglas.
- **Movimientos por nivel y entrenadores:** la potencia puede crecer con el nivel, como en 3DS.
- **Iniciales y equipos:** combinación de tipos de los iniciales, el rival conserva el suyo, equipos sin especies repetidas y Pokémon adicionales en jefes.
- **Salvajes y objetos:** zonas de un solo tipo, todas las especies antes de repetir y objetos aleatorios sin los poco útiles.

### Perfiles oficiales

- **DS:** nuevos OF-09 (Inverse Vanilla) y OF-10 (Inverse Chaos), y complemento «Combates inversos» en los demás. OF-03, OF-04 y OF-05 escalan la potencia de los movimientos. Los perfiles con mejoras de calidad de vida incluyen eclosión rápida y Caramelo Raro barato.
- **Espada y Escudo:** potencia progresiva en los movimientos por nivel (OF-03, OF-04 y OF-05) y eclosión rápida (OF-01 y OF-03 a OF-06). Las dos opciones están también en sus editores.

### Correcciones

- **Crear un perfil desde una ROM de DS:** el informe ya no cuenta como diferencia el relleno que el juego no lee. El perfil conserva ahora los combates dobles o individuales y la segunda habilidad de las formas alternativas.
- **Importar una receta:** los templates creados que guarda en su carpeta `.assets` se incorporan al perfil.

## Riesgos y limitaciones

- En DS, OF-01, OF-03 a OF-06 y OF-09 aparecen como «reducido». Faltan, según el perfil, intercambios que aceptan cualquier Pokémon, objetos persistentes, límites de nivel del jugador y experiencia al 150 %.
- En Espada y Escudo faltan objetos persistentes, Caramelo Raro reutilizable y combates inversos.
- En Negro, Blanco y Blanco 2 no están las opciones que modificarían el código protegido del juego, como el texto rápido.
- Los movimientos mejorados y los objetos «inteligentes» de los entrenadores se eligen con la tabla de tipos normal, también en los combates inversos.
- Las opciones y los perfiles de Blanco solo se han comprobado con datos de prueba, no con el juego real.
- Los perfiles oficiales de esta versión no funcionan en la preview.9 ni en anteriores.
- Los perfiles oficiales de 3DS no cambian.
- Siguen vigentes las limitaciones de la preview.9 que no se mencionan aquí. Consulta también [LIMITACIONES_ESTABLE.md](LIMITACIONES_ESTABLE.md).
- Trabaja siempre con copias y respalda tus partidas.

@DISTRIBUTION_WORKFLOW@
