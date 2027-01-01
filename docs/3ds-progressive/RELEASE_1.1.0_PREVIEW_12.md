# Definitive Randomizer v1.1.0-preview.12 — acceso anticipado

@DISTRIBUTION_STATUS@

Versión del paquete: **1.1.0-preview.12**. Commit exacto compilado: `@BUILD_COMMIT@`. `VERSION.txt` y `BUILD_PROVENANCE.json` identifican la misma compilación.

@DISTRIBUTION_METADATA@

Versión de **acceso anticipado**. Incluye todo lo de la [1.1.0-preview.11](RELEASE_1.1.0_PREVIEW_11.md) y, por tanto, lo de las versiones anteriores y de la estable 1.0.0. Si buscas la versión más probada, usa la 1.0.0 ([LINEAS_DE_VERSION.md](LINEAS_DE_VERSION.md)).

## Novedades de la preview.12

### Diamante Brillante y Perla Reluciente

El detalle de cada opción está en [SWITCH_DIAMANTE_BRILLANTE_PERLA_RELUCIENTE.md](SWITCH_DIAMANTE_BRILLANTE_PERLA_RELUCIENTE.md). «Mecánicas» tiene ahora una tarjeta para cada una:

- **Experiencia:** porcentaje de experiencia y experiencia solo para quien combate.
- **Tope de nivel** hasta vencer a cada líder y ganar la Liga.
- **Combates:** al doble de velocidad, con botón para quitarlo (palanca derecha); sin mochila contra entrenadores; sin afecto.
- **Combates dobles y varios equipos:** porcentaje de dobles y a quién afectan; hasta cuatro equipos por jefe, con estilo propio.
- **Captura** más fácil y sin penalización por nivel, y **probabilidad de shiny**.
- **Objetos de uso infinito:** Repelente, Caramelo, Cura y MT. Los tres primeros son objetos clave. Con el Caramelo Infinito eliges cuántos niveles subir de una vez.
- **Objetos en combate:** persistentes, y robados a la bolsa.
- **Centro Pokémon** sin esperas.
- **Subsuelo:** qué objetos salen al excavar, cuánto aguanta la pared, todos los Pokémon desde el principio, shiny visibles, otro aspecto y bicicleta. Al excavar pueden salir también la Escama Bella, la Escama Dragón, el Electrizador y el Magmatizador.
- **Pokémon de evento y de cierto día:** los que piden un regalo por internet, una partida de otro juego, un día o una hora concretos están siempre disponibles.
- **Legendarios** que reaparecen, **miel** al instante y **Poké Radar**.
- **Menú del equipo:** recordar movimientos y cambiar el mote.
- **Información:** tipo real de Poder Oculto y valoración de estadísticas.
- **Crianza y entrenamiento**, **precios**, objetos evolutivos, mentas y vitaminas **por medallas** y **compra única** en las tiendas especiales.
- **Intercambios** que aceptan cualquier Pokémon, y mapa sin desenfoque.

Además:

- Secciones nuevas **Objetos y precios** y **Recogida**, a mano o al azar.
- Escalado de niveles con la cronología de estos juegos, listas de movimientos por nivel más largas y salvajes con un reemplazo por mapa o por lugar.
- Corregido: en las guaridas del Subsuelo salía siempre el mismo Pokémon nuevo; «Especie pedida» de los intercambios no cambiaba lo que pedía el personaje.
- El maletín ya no cambia los modelos de los iniciales: con algunos, el juego se cerraba. El nombre y el Pokémon entregado sí son los nuevos.

### Todos los juegos

- **6 Pokémon por entrenador en la tabla de Level Caps:** elige quién lleva el equipo completo, o dáselo a todos los marcados con un botón. Antes solo se podía con todos los entrenadores importantes a la vez.

- **Mecánicas en todas las generaciones:** la mayoría de las que tenía solo algún juego llegan a los demás. El cuadro por juego y sus límites están en [MECANICAS_POR_JUEGO.md](MECANICAS_POR_JUEGO.md).
- **Los Pokémon de intercambio obedecen siempre**, también con topes de nivel propios.
- **Intercambios sorpresa:** el personaje no dice qué Pokémon recibes. En los juegos de 3DS, la Cápsula Habilidad tampoco dice la habilidad nueva.
- **Cronología por accesibilidad:** cada entrenador recibe el nivel del primer momento de la historia en que puedes llegar a él. Es la opción por defecto en los ajustes nuevos; los perfiles y plantillas anteriores, y los perfiles oficiales, conservan la suya.
- **Movimientos de las preevoluciones** en el recordador, con la opción de respetar su nivel.

### Juegos de 3DS, Nintendo DS y Espada/Escudo

- **Varios equipos por jefe:** de dos a cuatro, y el juego sortea uno en cada combate.
- **Más editores:** tabla de tipos, textos, mapas, instalaciones de combate, tutores y Recogida en más juegos, y creador de plantillas y randomización guiada también fuera de 3DS.

- **No usar evoluciones antes de su nivel** y **forzar la fase intermedia**, en salvajes y entrenadores.
- **Un reemplazo por mapa** en los salvajes.
- **Combates dobles:** elige a quién afectan.
- **Espada/Escudo:** sin mochila contra entrenadores.
- Corregido: el límite de movimientos por nivel en los juegos de 3DS, «Un tipo por entrenador» en la séptima generación y las tarjetas de Sol/Luna que no se abrían.
- **Nintendo DS:** «Mecánicas» en tarjetas, y la tabla de potencia de movimientos de los juegos de 3DS.

### Aplicación

- Los encuentros, los objetos del mapa y las tiendas de Nintendo DS, Espada/Escudo y Diamante Brillante/Perla Reluciente dicen en qué lugar están o qué venden, en vez de un número.
- «Mecánicas» de Espada/Escudo, en tarjetas y con textos nuevos.
- Tiendas de Nintendo DS y Diamante Brillante/Perla Reluciente en tabla vertical.
- El buscador (Ctrl+K) está a la vista en todos los juegos.
- **Descarga más pequeña:** el motor original, que usan el Batch clásico, los Global Template y el recordador de movimientos de Ultrasol/Ultraluna, comparte el .NET y las plantillas del programa. La carpeta `LegacyBatch` desaparece y los resultados no cambian.
- Secciones y botones con un solo nombre, en español. «Rebuild» se llama ahora «Reconstruir ROM», y «Sanity», «Compatibilidad garantizada».

## Instalación

- Extrae el ZIP en una carpeta nueva. Si lo extraes encima de una versión anterior, la carpeta `LegacyBatch` antigua queda sin uso y puedes borrarla.
- Si habías editado a mano los archivos de `LegacyBatch/Templates`, pasa esos cambios a `Templates`.

## Riesgos y limitaciones

- **Casi nada de lo nuevo se ha probado dentro del juego.** Se ha comprobado con los archivos reales y, en el código nuevo, con emulación.
- **Diamante Brillante/Perla Reluciente:** copia siempre `exefs` junto a `romfs`.
- **Compra única:** empieza una partida nueva y no cambies después lo que venden esas tiendas.
- **Negro, Blanco y sus secuelas:** el texto instantáneo, la lista de MT y olvidar las MO no son posibles, porque están en la parte firmada del juego.
- Un perfil con opciones nuevas no se puede aplicar en la preview.11 ni en anteriores.
- Siguen vigentes las limitaciones de la preview.11 que no se mencionan aquí. Consulta también [LIMITACIONES_ESTABLE.md](LIMITACIONES_ESTABLE.md).
- Trabaja siempre con copias y respalda tus partidas.

@DISTRIBUTION_WORKFLOW@
