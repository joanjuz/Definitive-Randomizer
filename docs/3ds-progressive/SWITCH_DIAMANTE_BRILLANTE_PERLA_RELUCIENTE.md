# Diamante Brillante y Perla Reluciente (Switch)

Estado: **beta**. Comprobado con los archivos reales de los dos juegos. **Sin prueba en el juego.**

## Qué necesitas

- Una extracción del juego con la actualización **1.3.0**: una carpeta con `RomFS` y `ExeFS`. El programa no descifra juegos.
- Los archivos de datos deben ser los originales, sin mods. Otras versiones se rechazan.

| Juego | ID del título | Compilación |
|---|---|---|
| Diamante Brillante | `0100000011D90000` | `94CEAE325C205C4B9D6F7235552F28FD` |
| Perla Reluciente | `010018E011D92000` | `38F59CBDA2EB9C44B72F94C4D25935A2` |

## Uso

1. «Abrir proyecto…» y elige la carpeta (o arrástrala a la ventana).
2. Elige las opciones en cada sección.
3. «Generar mod…»: elige dónde crear la carpeta. Se puede preparar para Ryujinx o para una tarjeta SD con Atmosphère.
4. Copia el mod donde indica su `LEEME.txt` y empieza una partida nueva.

La carpeta lleva `cambios.txt` (todo lo que cambió) y `receta-bdsp.json` (opciones y semilla). Con la misma receta se obtiene el mismo mod. La extracción nunca se modifica y una carpeta con contenido no se sobrescribe.

## Qué se puede randomizar

- **Encuentros:** hierba, surf, pesca, Poké Radar, miel, Jardín Trofeo, Gran Pantano y Subsuelo; niveles de los salvajes.
- **Entrenadores:** especies, niveles, evolución final desde un nivel, tipo de líderes y Alto Mando, inicial del rival e IA.
- **Iniciales** (al azar o elegidos), combates fijos, regalos, huevos e intercambios.
- **Pokémon:** reparto de estadísticas, tipos, habilidades con prohibiciones, objetos de los salvajes, ratio de captura, eclosión y evoluciones (también sin intercambio).
- **Movimientos:** por nivel, huevo, MT01 a MT92 y su compatibilidad, potencia, precisión, PP y tipos.
- **Objetos** del suelo y ocultos, y tiendas.

Nunca se reparten los movimientos que el juego oculta ni objetos sin nombre.

## Límites

- El maletín de los iniciales sigue mostrando a Turtwig, Chimchar y Piplup: esa imagen está en el programa del juego. El Pokémon recibido, los textos y el equipo del rival sí cambian.
- En los combates fijos, el modelo del mapa es el original. El combate y el grito son los del nuevo.
- Mesprit y Cresselia, que se mueven por el mapa, no cambian.
- Todavía no hay edición a mano, perfiles, perfiles oficiales, Batch ni análisis de ROM para estos juegos.

## Datos técnicos

- Los archivos de datos de la 1.3.0 son idénticos en los dos juegos; cada uno lee su tabla de encuentros (`FieldEncountTable_d` o `_p`).
- `pk3DS.Core/BDSP` lee y escribe los contenedores UnityFS y las tablas con su descripción de tipos. Solo se vuelven a escribir los archivos con cambios.
- El guion de la Columna Lanza (`d05r0116`) está dos veces en el archivo: se cambian las dos copias.
- El juego sigue recordando el inicial elegido por su número original (387, 390 o 393). El guion entrega la especie nueva a partir de él, así que el resto de la historia no cambia.

## Comprobaciones

- `--bdsp-only` y `--bdsp-ui-only`: sintéticas, en el CI.
- `--bdsp-probe`, `--bdsp-options-probe` y `--bdsp-ui-probe`: con la extracción real. Relectura sin cambios idéntica, todas las opciones juntas y por separado, mismos archivos con la misma semilla, equipos, movimientos, habilidades, evoluciones, MT, tiendas y objetos válidos.
- Los archivos generados también se abrieron con un lector independiente: mismos objetos, y solo cambian tablas de datos.

## Lista de pruebas en el juego

1. El juego arranca y permite crear una partida.
2. Al elegir cada maletín se recibe el inicial nuevo, y el rival usa el suyo en el primer combate.
3. Salvajes en la Ruta 202, pesca, miel y una guarida del Subsuelo.
4. Primer gimnasio: el líder conserva su tipo y sus Pokémon atacan.
5. Un objeto del suelo, uno oculto, una MT (nombre y descripción) y una tienda.
6. Un combate fijo (Drifloon o un legendario): combate, captura y que no reaparezca.
7. Un regalo o huevo, y un intercambio.
8. Una evolución que antes necesitaba intercambio.
