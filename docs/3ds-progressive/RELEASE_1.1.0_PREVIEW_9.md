# Definitive Randomizer v1.1.0-preview.9 — acceso anticipado

@DISTRIBUTION_STATUS@

Versión del paquete: **1.1.0-preview.9**. Commit exacto compilado: `@BUILD_COMMIT@`. `VERSION.txt` y `BUILD_PROVENANCE.json` identifican la misma compilación.

@DISTRIBUTION_METADATA@

Versión de **acceso anticipado**. Incluye todo lo de la [1.1.0-preview.8](RELEASE_1.1.0_PREVIEW_8.md) y, por tanto, lo de las versiones anteriores y de la estable 1.0.0. Si buscas la versión más probada, usa la 1.0.0 ([LINEAS_DE_VERSION.md](LINEAS_DE_VERSION.md)).

## Novedades de la preview.9

Se han comprobado con juegos reales, revisando los archivos generados. **Todavía no se han probado en el juego.**

### Crear un perfil desde una ROM ya hecha

En **Perfiles**, «Crear desde una ROM…» («Crear desde un mod…» en Espada y Escudo) compara una ROM terminada, hecha con cualquier herramienta, con el mismo juego limpio y crea un perfil para repetirla. Tus archivos solo se leen. Funciona con X/Y, Rubí Omega/Zafiro Alfa, Sol/Luna, Ultrasol/Ultraluna, Espada/Escudo, Diamante, Platino, HeartGold, Negro, Blanco y Blanco 2.

- **Copia fiel:** repite los valores de la ROM.
- **Misma estructura:** conserva lo que la caracteriza, como los niveles o los métodos de evolución, y vuelve a sortear lo que elijas.
- Un informe enumera lo que no se puede repetir.

### Nintendo DS

- **Perfiles oficiales OF-01 a OF-08** para Diamante, Platino, HeartGold, Negro, Blanco y Blanco 2.
- **Batch desde un perfil:** hasta 20 ROM, cada una con su semilla, y un informe para repetir el lote.
- El plan muestra el nivel de los líderes, el Alto Mando y el Campeón, para usarlo como tope.

### Batch

«Mi biblioteca» y «Oficiales» están ahora en el mismo espacio, con pestañas, en 3DS, Espada/Escudo y DS.

### Correcciones

- **X/Y y Rubí Omega/Zafiro Alfa:** los objetos equipados aleatorios de los entrenadores no cambiaban nada. Ahora se sortean.
- **X/Y y Rubí Omega/Zafiro Alfa:** los premios aleatorios y el ajuste de nivel de los entrenadores se aplicaban aunque estuvieran apagados si quedaba guardado un porcentaje. Ya no.
- **Espada y Escudo:** al cambiar de especie, los Pokémon de los entrenadores conservaban los movimientos de la anterior. Ahora usan los de la nueva; se puede desactivar.
- **HeartGold:** los salvajes con BST progresivo daban un error.
- **HeartGold, Negro, Blanco y Blanco 2:** elegir los iniciales después de cambiar los tipos daba un error.

**Perfiles anteriores de X/Y y Rubí Omega/Zafiro Alfa:** si usan alguna de las tres opciones de entrenadores corregidas, la misma semilla da ahora otros entrenadores.

## Riesgos y limitaciones

- Un perfil creado desde una ROM no lleva modelos, textos, mapas, scripts ni código. Solo se aplica a un juego limpio de la misma edición.
- Las reglas de «Misma estructura» se deducen de los datos: revísalas antes de guardar. La semilla original no se puede recuperar.
- En DS, OF-01 y OF-03 a OF-07 aparecen como «reducido». Faltan, según el perfil, límites de nivel del jugador, potencia progresiva de los movimientos, objetos persistentes, Caramelo Raro reutilizable y eclosión rápida, entre otros. No hay combates inversos (OF-09 y OF-10).
- Los perfiles oficiales de Blanco solo se han comprobado con datos de prueba, no con el juego real.
- Los perfiles oficiales de 3DS y de Espada y Escudo no cambian.
- Siguen vigentes las limitaciones de la preview.8 que no se mencionan aquí. Consulta también [LIMITACIONES_ESTABLE.md](LIMITACIONES_ESTABLE.md).
- Trabaja siempre con copias y respalda tus partidas.

@DISTRIBUTION_WORKFLOW@
