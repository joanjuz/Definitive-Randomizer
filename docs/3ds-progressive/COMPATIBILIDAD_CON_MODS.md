# Compatibilidad con mods

Estado: **beta**. Comprobado sobre los archivos de cada mod; falta la prueba en juego.

| Mod | Versión comprobada | Juego |
| --- | --- | --- |
| [Pokémon USUM Expansion](https://github.com/TheSomewhatUnknownGuy/PokemonUSUMExpansion) | Repositorio del 23 de diciembre de 2026 (`5c568e90`) | Ultrasol y Ultraluna (USA 1.0) |
| [Boundless Black 2](https://www.brockprojects.net/pokemon/boundless-black-2), edición española de Oscar Brock | 1.0.9 (CRC32 `7E9D5A07`) | Nintendo DS, código `IMWE` |

El programa no incluye archivos de estos mods: los pone el usuario. Los juegos sin modificar generan los mismos archivos que antes, byte a byte.

## USUM Expansion

### Cómo se usa

1. Extrae tu Ultrasol o Ultraluna con el programa, como siempre.
2. Copia encima el contenido del mod: `romfs` sobre la carpeta RomFS y `exefs/code.bin` sobre el de ExeFS. El archivo de modelos (`a/0/9/4`) se descarga aparte, desde la página del mod.
3. Abre el proyecto. El programa reconoce el juego ampliado por sus tablas.
4. Antes del primer cambio, usa **Herramientas ROM › Integridad CRO/CRR** y reconstruye. Los CRO del mod traen hashes desfasados y los editores que escriben en ellos lo piden.

### Qué funciona

- 1025 especies, sus formas y Megas, 920 movimientos, 1023 objetos y habilidades nuevas en los editores.
- Generaciones 8 y 9 en salvajes, entrenadores, estáticos y evoluciones. Los huecos sin datos no entran en los sorteos.
- Los perfiles oficiales. Se adaptan al elegirlos: añaden las generaciones 8 y 9 y dejan fuera Mega Ability Sync, el recordador y los intercambios abiertos. El mod no cambia los entrenadores ni los encuentros, así que los niveles y topes medidos siguen valiendo.
- Perfiles propios y Batch por perfil. Un perfil creado aquí no se aplica a un USUM normal, y lo explica.

### Parches

| Parche | Con la Expansion |
| --- | --- |
| Topes de nivel, objetos persistentes, Shiny Rate | Sí |
| Multitipo, Sistema Alfa y Disfraz para otras especies | Sí |
| Caramelos Raros con cantidad | Sí |
| Mentas | Sí, sin iconos propios |
| Efectos de Escudo Real, Neblina, Chapoteolodo e Hidrochorro | Sí |
| Mega Ability Sync | No: el mod guarda las habilidades de otra forma |
| Efectos de Meditación, Pantalla de Humo, Cerrojo Feérico, Conjuro, Giro Vil, Deseo y Pesadilla | No: el mod cambia ese código |
| Recordador de movimientos e intercambios que aceptan cualquier Pokémon | No: ocuparía la zona de código del mod |

Los parches admitidos se instalan también juntos, y solo escriben en puntos que el mod conserva como en el original o en espacio vacío.

### Todavía no disponible

- Batch clásico y Global Template, análisis de ROM y exportación al Tracker.
- Los textos en chino: el mod no los amplía.

## Boundless Black 2

### Cómo se usa

Abre la ROM `.nds` en el apartado de Nintendo DS. La original no se modifica: el resultado se exporta aparte.

### Qué funciona

- Las 1025 especies, con filtros por generación de la 1 a la 9, legendarios y singulares. El hack usa su propia numeración interna y el programa la traduce.
- Salvajes, entrenadores, iniciales, movimientos por nivel, movimientos huevo, evoluciones, estadísticas, tipos (con Hada), habilidades, compatibilidad de MT, intercambios, objetos del suelo y las tiendas que venían de Blanco 2.
- 126 combates fijos, regalos, huevos y fósiles, incluidos los que añade el hack. Se localizan por las instrucciones del guion, no por posiciones fijas.
- Perfiles propios y Batch. No se mezclan con los de Blanco 2.
- Ajustes: Recogida aleatoria, eclosión rápida, sin EV, precios, Caramelo Raro barato y sin Huevo Suerte gratis.

### Qué no está disponible

- Tutores y combates dobles: el hack cambia el código donde están. También la lista de MT, que en estos juegos no se modifica.
- Captura garantizada, tabla de tipos, música de PS bajos y correr sin Deportivas, por el mismo motivo.
- Las tiendas nuevas del hack y sus topes de nivel no se tocan.
- Perfiles oficiales y análisis de ROM.

### Otras versiones

Se comprueban los nombres de varias especies antes de abrir. Una versión que las ordene de otra manera se rechaza con el motivo. La 1.1.0 y la edición inglesa no se han probado.

## Qué probar en juego

1. **Expansion:** iniciar partida, combate salvaje y contra entrenador con especies de las generaciones 8 y 9, captura, evolución, Megaevolución nueva y guardar y cargar.
2. **Expansion con parches:** tope de nivel con experiencia y con Caramelo Raro, objeto consumido que vuelve tras el combate, y una menta.
3. **Boundless:** elegir inicial, primer combate del rival, un combate fijo, un regalo, un intercambio, una tienda y guardar y cargar.
4. **Los dos:** repetir el mismo perfil y semilla da el mismo juego.

## Para desarrollo

- `GameLimits` lee los tamaños de las tablas del proyecto. Con los del juego original usa las constantes de siempre. Si las tablas no coinciden entre sí, el proyecto se rechaza con el motivo.
- `NdsSpeciesSet` traduce los ID internos de un juego de DS a su número de Pokédex.
- `NdsScriptStatics` localiza los combates y regalos de un hack de Blanco 2 por sus instrucciones.
- Pruebas: `--usum-expansion-only`, `--nds-boundless-only` y las sondas reales de [RUNNER_PRUEBAS.md](RUNNER_PRUEBAS.md).
