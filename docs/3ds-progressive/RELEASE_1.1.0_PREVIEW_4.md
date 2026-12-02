# Definitive Randomizer v1.1.0-preview.4 — acceso anticipado

@DISTRIBUTION_STATUS@

Versión del paquete: **1.1.0-preview.4**. Commit exacto compilado: `@BUILD_COMMIT@`. `VERSION.txt` y `BUILD_PROVENANCE.json` identifican la misma compilación.

@DISTRIBUTION_METADATA@

Versión de **acceso anticipado**. Contiene todo lo de la [1.1.0-preview.3](RELEASE_1.1.0_PREVIEW_3.md) (y, por tanto, de la preview.2 y de la estable 1.0.0), más el ciclo de reproducibilidad y progresión de esta preview (PR #152–#160). Si buscas la versión más probada, usa la 1.0.0 ([LINEAS_DE_VERSION.md](LINEAS_DE_VERSION.md)).

## Novedades de la preview.4

En cada tabla, la columna **Juegos** indica dónde está implementada la función (compatibilidad técnica, acreditada con pruebas automáticas, copias reales y Batch). La columna **Evidencia** indica lo comprobado jugando. Las pruebas en juego de esta preview las realizó el propietario con una ROM de Pokémon Y y una de Pokémon Ultra Luna generadas con Batch desde una receta; aprobó todos los casos propuestos. Eso no acredita las demás funciones ni los demás juegos.

| Función | Juegos | Valor predeterminado | Evidencia |
| --- | --- | --- | --- |
| **Historial, Global Template y perfiles portátiles** (PR #152, #158) | Nintendo 3DS | Siempre activo | Y: receta y perfil importados en copias limpias sin los archivos originales, y la receta reproducida con Batch. Ultra Luna: receta importada sin los archivos originales y reproducida con Batch (su perfil se generó, pero su importación no se probó). Aprobado en juego en ambos. |
| **Progressive Trainer Scaling V2** (PR #153) | Solo X/Y | Los ajustes nuevos usan la versión 2; las plantillas y recetas sin el campo siguen reproduciendo la versión 1 | Aprobado en juego en Y (caps 16, 30, 37, 45, 47, 52, 65, 78, 82 y 85, curva 2,4, separación 3). |
| **Progressive Level Up Moves** («Escalar potencia según el nivel») (PR #154, #156) | X/Y, Rubí Omega/Zafiro Alfa, Sol/Luna, Ultra Sol/Ultra Luna | Desactivada | Aprobado en juego en Y y Ultra Luna. |
| **Progressive Move Power** con tabla configurable (PR #155) | X/Y, Rubí Omega/Zafiro Alfa, Sol/Luna, Ultra Sol/Ultra Luna | Desactivada; tabla inicial de diez filas | Aprobado en juego en Y (tabla personalizada) y Ultra Luna (tabla inicial). |
| **Garantizar al menos un movimiento ofensivo** (PR #157) | Los mismos que Progressive Move Power | Desactivada | Aprobado en juego en Y y Ultra Luna. |
| **Corrección de Megapiedras** (PR #159) | Sol/Luna y Ultra Sol/Ultra Luna | Siempre activa | Aprobado en juego en Ultra Luna (Giovanni y entrenadores con Mega). |
| **Corrección de learnsets pequeños** (PR #160) | X/Y, Rubí Omega/Zafiro Alfa, Sol/Luna, Ultra Sol/Ultra Luna | Siempre activa | Comprobado con datos reextraídos de Y; ver el aviso de semillas más abajo. |

### Historial, Global Template y perfiles portátiles

Un Global Template o un perfil compartible creado desde el historial reproduce lo que se aplicó **sin depender de los archivos que se usaron**: los templates CSV de evoluciones y movimientos viajan dentro de la receta, el orden de las operaciones se conserva y lo que la receta no puede reproducir se declara como cobertura parcial en lugar de omitirse. En X/Y, la receta incluye ahora **Player Level Caps, las mentas y sus iconos** con los parámetros que quedaron instalados; una mecánica solo se incluye si el proyecto abierto la tiene realmente instalada, y las retiradas o deshechas no entran. Persistent Items viaja como operación del historial. Limitación: usar un Global Template cargado junto con el historial sigue siendo una combinación documentada como deuda técnica; crea la receta a partir del historial.

### Progressive Trainer Scaling V2 (solo Pokémon X/Y)

Nueva cronología de Kalos situada por evidencias (walkthrough, mapas del juego y requisitos de acceso) y un cálculo del equipo completo dentro de la ventana disponible. Se configura en «Política global de Level Caps»: **versión del escalado** (1 = anterior, 2 = Kalos V2) y **curvatura** (1,60 por defecto, de 0,5 a 4), junto con la separación de nivel con los entrenadores anteriores. Una plantilla sin el campo de versión reproduce la versión 1 sin cambios. Los siete entrenadores que la versión 1 dejaba sin asignar ya no son una limitación: cuatro (Amancio, Dean, Gabrielle y Harry) quedan identificados por walkthrough y mapa, y los otros tres (Mable, el Golbat del laboratorio y el Scrafty de la guarida) comparten equipo con otro registro que cae en la misma ventana, así que su nivel no cambia. Limitaciones: 259 entrenadores sin evidencia de ubicación conservan la ventana de la versión 1 (restaurantes, instalaciones y registros sin uso); Sol/Luna, Ultra Sol/Ultra Luna, Rubí Omega/Zafiro Alfa, Nintendo DS y Switch no cambian. Detalle: [ESCALADO_ENTRENADORES_XY_V2.md](ESCALADO_ENTRENADORES_XY_V2.md).

### Progressive Level Up Moves (Nintendo 3DS)

Opción de «Randomizar todos» en Level Up Moves: los movimientos ofensivos del aprendizaje se ordenan de menor a mayor potencia efectiva, sin extraer números aleatorios (misma semilla, mismo conjunto). Desactivada, el orden sigue siendo aleatorio. Las exclusiones efectivas (MO, daño fijo, Movimientos Z…) se guardan en el historial y se reproducen. Nintendo DS y Espada/Escudo no la tienen. Detalle: [LEVEL_UP_ESCALADO_POTENCIA.md](LEVEL_UP_ESCALADO_POTENCIA.md).

### Progressive Move Power (Nintendo 3DS)

Limita la potencia de los movimientos ofensivos de cada Pokémon de entrenador según su **nivel final**, con una tabla editable (nivel mínimo y máximo, potencia mínima y máxima; importación y exportación CSV; restaurar valores iniciales). Valores iniciales: 1–10 → 55, 11–16 → 65, 17–23 → 75, 24–30 → 85, 31–37 → 95, 38–47 → 110, 48–52 → 120, 53–65 → 140, 66–78 → 160 y 79–100 → 250. Trata aparte el daño fijo, el multigolpe, el reflejo, la potencia variable y los KO directos (nunca permitidos con la tabla activa). Metrónomo y los movimientos originales conservados quedan exentos. Si la configuración no deja ningún moveset válido, la randomización se bloquea con un diagnóstico en lugar de superar el máximo. Desactivada por defecto; no se aplica a Nintendo DS ni a Espada/Escudo. Detalle: [PROGRESSIVE_MOVE_POWER.md](PROGRESSIVE_MOVE_POWER.md).

**Limitación importante:** con la fuente de movimientos «Original», Progressive Move Power no actúa sobre los movimientos originales ni sobre los implícitos de la historia (cuentan como «conservados»). Para limitar toda la potencia usa movimientos por nivel o aleatorios.

### Garantizar al menos un movimiento ofensivo

Opción subordinada a Progressive Move Power, **desactivada por defecto**. Si un Pokémon de entrenador se quedaría solo con movimientos de estado por falta de ataques válidos, recibe **excepcionalmente un ataque ajeno a su learnset natural** o configurado. El ataque respeta el rango de potencia del nivel, las exclusiones y las reglas del entrenador, no se repite, nunca supera el máximo y prioriza el STAB y la mejor estadística; se descartan los que dejan fuera de combate al usuario o dependen de condiciones que el Pokémon no cumplirá. Si no existe ninguno, la randomización se bloquea con un diagnóstico. El informe cuenta cuántos Pokémon lo necesitaron. Las recetas anteriores conservan su significado (la opción no se escribe mientras está apagada).

### Corrección de Megapiedras (Sol/Luna y Ultra Sol/Ultra Luna)

Cuando el motor sustituía a un portador de Megapiedra por otra Mega, el paso de objetos aleatorios y Smart Items podía sobrescribir la piedra y la Mega no podía evolucionar (en Ultra Luna, los dos Giovanni del postgame). Ahora la casilla elegida conserva la piedra de su especie; el resto de la selección de objetos, la Mega garantizada, los movimientos Z y los encuentros tempranos no cambian. X/Y no tiene esa ruta de sustitución.

### Corrección de learnsets pequeños (aviso sobre semillas)

La randomización de Level Up exigía dos ataques incluso en aprendizajes de un solo movimiento (Ditto, Abra, Unown, Beldum…); al ser imposible, podía devolver un movimiento excluido (por ejemplo, Cascada en el Ditto de Y). Ahora el mínimo de ataques se adapta al tamaño, el resultado siempre respeta las exclusiones y, si no existe ninguna combinación válida, se informa del conflicto. Los aprendizajes de dos o más movimientos conservan sus sorteos.

> **Aviso: semillas de versiones anteriores.** Los aprendizajes de un solo movimiento consumen menos números aleatorios que antes. **Una semilla o una receta de una versión anterior reproducida con esta versión puede dar otros aprendizajes y otras acciones posteriores que comparten el generador (otros aprendizajes, entrenadores…).** Las ROM ya generadas no cambian. Genera de nuevo la ROM; no esperes obtener el mismo resultado con la misma semilla.

### Batch y reproducción

Batch reproduce recetas con las opciones anteriores, incluidas las de X/Y (caps, mentas, iconos y Persistent Items) y la semilla fijada con la acción `rng.seed` de la receta de X/Y. En Gen7 la semilla de cada ROM es aleatoria: no se puede fijar (posible mejora futura).

## Riesgos y limitaciones

- Las funciones de esta preview están **implementadas en los juegos indicados**; no las presentes como disponibles en otros. Progressive Trainer Scaling V2 es solo de X/Y.
- La evidencia jugable de la preview.4 es de Pokémon Y y Pokémon Ultra Luna (ROM generadas con Batch desde una receta); Rubí Omega/Zafiro Alfa, Sol/Luna y Ultra Sol tienen pruebas automáticas, no prueba jugable de estas funciones.
- Un Pokémon puede recibir un ataque de emergencia ajeno a su learnset si activas la garantía ofensiva.
- Progressive Move Power con la fuente «Original» no limita los movimientos originales ni los implícitos.
- Con Progressive Move Power activado, una configuración sin ningún moveset válido se bloquea con un diagnóstico.
- Un Global Template cargado combinado con el historial es deuda técnica documentada.
- Las limitaciones de la preview.3 (validación jugable por casos y mentas y Persistent Items solo con los textos de los volcados acreditados) y de la preview.2 siguen vigentes, salvo la de los siete entrenadores ambiguos de la curva de Kalos, resuelta por la versión 2 de Trainer Scaling; ver sus notas y [LIMITACIONES_ESTABLE.md](LIMITACIONES_ESTABLE.md).
- Trabaja siempre con copias y respalda tus partidas.

@DISTRIBUTION_WORKFLOW@
