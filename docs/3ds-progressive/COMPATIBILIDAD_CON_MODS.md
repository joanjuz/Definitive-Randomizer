# Compatibilidad con mods

Estado: **beta**. Comprobado sobre los archivos de cada mod; falta la prueba en juego.

| Mod | Versión comprobada | Juego |
| --- | --- | --- |
| [Pokémon USUM Expansion](https://github.com/TheSomewhatUnknownGuy/PokemonUSUMExpansion) | Repositorio del 23 de diciembre de 2026 (`5c568e90`) | Ultrasol y Ultraluna (USA 1.0) |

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
| Recordador de movimientos | No: ocuparía la zona de código del mod |

Los parches admitidos se instalan también juntos, y solo escriben en puntos que el mod conserva como en el original o en espacio vacío.

### Todavía no disponible

- Perfiles oficiales, Batch clásico y Global Template, análisis de ROM y exportación al Tracker.
- Los textos en chino: el mod no los amplía.

## Qué probar en juego

1. **Expansion:** iniciar partida, combate salvaje y contra entrenador con especies de las generaciones 8 y 9, captura, evolución, Megaevolución nueva y guardar y cargar.
2. **Expansion con parches:** tope de nivel con experiencia y con Caramelo Raro, objeto consumido que vuelve tras el combate, y una menta.

## Para desarrollo

- `GameLimits` lee los tamaños de las tablas del proyecto. Con los del juego original usa las constantes de siempre. Si las tablas no coinciden entre sí, el proyecto se rechaza con el motivo.
- Pruebas: `--usum-expansion-only` y las sondas reales de [RUNNER_PRUEBAS.md](RUNNER_PRUEBAS.md).
