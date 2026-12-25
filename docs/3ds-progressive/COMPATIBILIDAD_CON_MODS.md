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
- Las habilidades que solo funcionan en su propia especie (Cara de Hielo, Cambio Heroico, Tragamisil, Modo Daruma y otras) no se sortean. Multitipo, Sistema Alfa y Disfraz sí, porque hay parches para usarlas en cualquiera.
- Los perfiles oficiales. Se adaptan al elegirlos: añaden las generaciones 8 y 9 y conservan todas sus operaciones. El mod no cambia los entrenadores ni los encuentros, así que los niveles y topes medidos siguen valiendo.
- Perfiles propios y Batch por perfil. Un perfil creado aquí no se aplica a un USUM normal, y lo explica.
- Análisis de ROM: compara tu juego con el mismo mod sin randomizar. Como el mod se actualiza a menudo, no hay huellas para reconocer una copia limpia: la eliges y confirmas tú.

### Parches

| Parche | Con la Expansion |
| --- | --- |
| Topes de nivel, objetos persistentes, Shiny Rate | Sí |
| Multitipo, Sistema Alfa y Disfraz para otras especies | Sí |
| Caramelos Raros con cantidad | Sí |
| Mentas | Sí, sin iconos propios |
| Mega Ability Sync | Sí, con las habilidades de nueve bits del mod |
| Los once efectos de combate (Escudo Real, Neblina, Chapoteolodo, Hidrochorro, Meditación, Pantalla de Humo, Cerrojo Feérico, Conjuro, Giro Vil, Deseo y Pesadilla) | Sí |
| Recordador de movimientos e intercambios que aceptan cualquier Pokémon | Sí, en el espacio que el mod deja libre |

Los parches se instalan también todos juntos, y solo escriben en puntos que el mod conserva como en el original o en espacio vacío.

### Todavía no disponible

- Batch clásico y Global Template (usa Perfiles y el Batch por perfil) y exportación al Tracker.
- Los textos en chino: el mod no los amplía.

## Boundless Black 2

### Cómo se usa

Abre la ROM `.nds` en el apartado de Nintendo DS. La original no se modifica: el resultado se exporta aparte.

### Qué funciona

- Las 1025 especies, con filtros por generación de la 1 a la 9, legendarios y singulares. El hack usa su propia numeración interna y el programa la traduce.
- Salvajes, entrenadores, iniciales, movimientos por nivel, movimientos huevo, evoluciones, estadísticas, tipos (con Hada), habilidades, compatibilidad de MT, intercambios, objetos del suelo y tutores.
- Las tiendas de Blanco 2 y las propias del hack. Al randomizar quedan como están las que venden MT, megapiedras, mentas u objetos con precio propio; a mano se pueden editar todas.
- Las habilidades por encima de la 255 llevan la marca que el hack exige para leerlas. Una ROM randomizada con un paquete de prueba anterior no la tiene y muestra otras habilidades, entre ellas Superguarda: hay que volver a randomizarla desde la original.
- «Permitir MO» y la compatibilidad de MT por tipo usan la lista de MT real del hack.
- Combates dobles.
- 126 combates fijos, regalos, huevos y fósiles, incluidos los que añade el hack. Se localizan por las instrucciones del guion, no por posiciones fijas.
- Perfiles propios y Batch. No se mezclan con los de Blanco 2.
- Los diez perfiles oficiales, adaptados desde los de Blanco 2 sin la tabla de tipos. Sus niveles parten de los del hack y no se han medido.
- Análisis de ROM, con la ROM original del hack como base. Si todo está randomizado, el perfil puede pasar de 4 MB: la pantalla lo avisa y basta con desmarcar algún apartado.
- Ajustes: correr sin Deportivas, captura garantizada, sin música de PS bajos, Recogida aleatoria, eclosión rápida, sin EV, precios, Caramelo Raro barato y sin Huevo Suerte gratis.

### Qué no está disponible

- La tabla de tipos: el hack usa una propia, con Hada, dentro del ARM9, que en estos juegos no se modifica. Lo mismo pasa con la lista de MT, igual que en Negro, Blanco y Blanco 2.
- Los topes de nivel del hack no se tocan.
- Una ROM ya exportada no vuelve a admitir cambios en iniciales, tutores ni dobles, como en los demás juegos de DS. Parte siempre de la original.

### Otras versiones

Se comprueban los nombres de varias especies antes de abrir. Una versión que las ordene de otra manera se rechaza con el motivo. La 1.1.0 y la edición inglesa no se han probado; si su código cambia, los tutores, los dobles, los iniciales y los ajustes de código se desactivan solos y el resto sigue disponible.

## Qué probar en juego

1. **Expansion:** iniciar partida, combate salvaje y contra entrenador con especies de las generaciones 8 y 9, captura, evolución, Megaevolución nueva y guardar y cargar.
2. **Expansion con parches:** tope de nivel con experiencia y con Caramelo Raro, objeto consumido que vuelve tras el combate, una menta, el recordador en una cafetería, un intercambio con otra especie y una Mega con habilidad cambiada.
3. **Boundless:** elegir inicial, primer combate del rival, un combate fijo, un regalo, un intercambio, una tienda del hack, un tutor, un combate doble de entrenador y guardar y cargar.
4. **Los dos:** repetir el mismo perfil y semilla da el mismo juego.

## Para desarrollo

- `GameLimits` lee los tamaños de las tablas del proyecto. Con los del juego original usa las constantes de siempre. Si las tablas no coinciden entre sí, el proyecto se rechaza con el motivo.
- `NdsSpeciesSet` traduce los ID internos de un juego de DS a su número de Pokédex.
- `NdsScriptStatics` localiza los combates y regalos de un hack de Blanco 2 por sus instrucciones.
- `UsumExpansionCode` reparte entre las rutinas propias el hueco que deja el mod en `code.bin`; `LegacyCroLayout` sigue el desplazamiento de las tablas de `Battle.cro`.
- El pie BLZ de los overlays y del ARM9 de Boundless lleva más relleno del habitual; el lector respeta el tamaño que declara.
- Habilidades de Boundless: byte bajo en `0x18`–`0x1A` y alto en `0x35`–`0x37` de cada fila. El juego solo suma el alto si `0x39`–`0x3B` valen `42 32 01`; sin la marca, la 281 se lee como la 25.
- La lista de MT de Boundless está en el ARM9 comprimido, y su comienzo se repite en otro sitio: solo vale la que tiene todos los movimientos distintos y existentes.
- «Hazte con todos» y «Usar todas las especies antes de repetir» van antes que la fuerza por nivel y el tema de tipo, igual que en los demás juegos de DS.
- Movimientos aleatorios de entrenadores en la Expansion: el mínimo de STAB usa los tipos de la forma. Los juegos originales conservan los de la especie base para no cambiar sus semillas.
- Pruebas: `--usum-expansion-only`, `--nds-boundless-only` y las sondas reales de [RUNNER_PRUEBAS.md](RUNNER_PRUEBAS.md).
