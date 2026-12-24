# Perla, SoulSilver y Negro 2

Tres juegos de Nintendo DS que comparten estructura con otro ya admitido. Cada uno tiene su propio perfil, con posiciones y huellas medidas en su ROM.

| Juego | Código / revisión | Juego hermano |
|---|---|---|
| Perla (Europa) | `APAE` / 13 | Diamante (USA, rev. 5) |
| SoulSilver (España) | `IPGS` / 0 | HeartGold (USA) |
| Negro 2 (España) | `IRES` / 0 | Blanco 2 (USA/EUR) |

Otras regiones o revisiones se rechazan. Para añadirlas hace falta medir su ROM.

## Qué funciona

- Las mismas opciones que en el juego hermano: iniciales, salvajes, entrenadores, combates fijos y regalos, intercambios, objetos, tiendas, datos de Pokémon, movimientos, Level Up, evoluciones, MT y movimientos huevo. También los tutores, salvo en Perla, que no tiene, igual que Diamante.
- Ajustes de juego, editor de mapas y eventos, proyectos persistentes, tus perfiles, Batch y análisis de ROM.
- Los diez perfiles oficiales. El programa toma los del juego hermano, que tiene los mismos entrenadores y tablas, y crea un documento propio para cada juego. El catálogo no cambia. Un perfil de un juego no se aplica en otro.
- En SoulSilver, los textos en español que nombran a los iniciales y a los movimientos de las MT y del tutor del Encinar se actualizan.

## Qué cambia entre hermanos

- **Perla y Diamante:** encuentros, estadísticas y textos usan archivos o contenidos propios. El ARM9 y los overlays difieren por direcciones; objetos ocultos, tiendas, MT y MO están en las mismas posiciones.
- **SoulSilver y HeartGold:** encuentros propios (`a/1/3/6`) y textos en español. Los objetos ocultos y las cabeceras de mapa están en otra posición del ARM9.
- **Negro 2 y Blanco 2:** encuentros y textos propios. La lista de tutores está en otra posición del overlay. El ARM9 es DSi y no se modifica.

## Comprobaciones

- `--nds-sister-only`: perfiles, familias, perfiles oficiales con sus complementos y rechazo entre juegos (sintética).
- `--nds-sister-probe <carpeta nueva> <ROM>`: abre todos los mapas, edita un NPC, exporta, relee y deshace hasta recuperar la ROM original byte a byte. También relee una ROM randomizada con OF-03.
- Con las tres ROM reales se han aplicado todas las secciones, los ajustes de `--nds-upr-probe` y los diez perfiles oficiales de `--nds-official-real`.
- Diamante, Platino, HeartGold, Negro, Blanco y Blanco 2 generan la misma ROM que antes de añadir estos juegos, con la misma semilla.

**No se ha probado en el juego.** Conviene comprobar el inicio de la partida, los iniciales, un combate con el rival, una captura, una tienda y el primer gimnasio de cada juego.
