# Mega Ability Sync · Pokémon X / Pokémon Y

Estado: **experimental, sin prueba en juego.** Comprobado sobre los archivos reales de X e Y y en un emulador de CPU que ejecuta las rutinas originales del juego. No se ha probado un combate real entre dos consolas.

## Qué resuelve

En un combate entre dos juegos randomizados de forma distinta, la habilidad de una megaevolución sale de la tabla de cada juego. Con el parche **en los dos juegos**, cada megaevolución usa la habilidad del juego de su dueño. Las tablas no se igualan. Es la misma función que en [Ultra Sol y Ultra Luna](MEGA_ABILITY_SYNC_USUM.md), hecha de nuevo para X/Y: no se trasladan posiciones entre juegos.

## Qué cambia

Solo `DllBattle.cro` (idéntico en X y en Y) y la integridad CRO/CRR.

| Sitio | Cambio |
| --- | --- |
| `0x1743C` | Tamaño del paquete del equipo: `0x618` → `0x624` |
| `0x17464` | Envío: después del equipo, sin cambiarlo, 12 bytes (marca `MAS`, protocolo 1, seis habilidades y suma de comprobación) |
| `0x17994` | Recepción: si el paquete de equipo de ese participante es válido, guarda la habilidad con las dos copias de cada Pokémon del rival |
| `0xA80C`, `0x1BBAC` | Megaevolución en la vista y en el cálculo: tras el cambio de forma original, aplica la habilidad guardada |
| `0xCD400` | Bloque nuevo en el relleno del segmento de código, detrás del de Player Level Caps |

El equipo propio y los compañeros que controla el juego no se tocan. La habilidad recibida viaja en un campo de recuerdos de la copia en memoria del Pokémon rival: no llega a la partida.

| Situación | Resultado |
| --- | --- |
| Los dos con el parche | Cada megaevolución usa la habilidad del juego de su dueño |
| Solo uno, u otra versión del protocolo | Los dos juegos se comportan como el original |
| X contra Y | Igual que X contra X |

## Instalación

En «Mecánicas y CRO», tarjeta «Mega Ability Sync · X/Y», o como operación `patch.mega-ability-sync` de un perfil. Se instala con `1` y se retira con `0`, con vista previa e historial. Después hay que reconstruir la ROM. Convive en cualquier orden con Player Level Caps, Persistent Items, las mentas y Escudo Real: cada instalador reconoce los demás y conserva el parche. Una instalación a medias se rechaza y no se repara sola.

## Pruebas pendientes en juego

1. Combate por enlace X–Y con el parche en los dos y tablas distintas: habilidad correcta de las dos megaevoluciones en las dos pantallas.
2. Lo mismo con el parche en uno solo: el combate funciona como el original.
3. Combate doble y múltiple.
4. Un combate normal contra un entrenador con megaevolución.
