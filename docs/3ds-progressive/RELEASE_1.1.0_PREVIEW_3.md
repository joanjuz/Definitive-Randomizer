# Definitive Randomizer v1.1.0-preview.3 — acceso anticipado

@DISTRIBUTION_STATUS@

Versión del paquete: **1.1.0-preview.3**. Commit exacto compilado: `@BUILD_COMMIT@`. `VERSION.txt` y `BUILD_PROVENANCE.json` identifican la misma compilación.

@DISTRIBUTION_METADATA@

Versión de **acceso anticipado**. Contiene todo lo de la [1.1.0-preview.2](RELEASE_1.1.0_PREVIEW_2.md) (y, por tanto, de la estable 1.0.0), más lo integrado en `main` después de ella (PR #114–#150). Si buscas la versión más probada, usa la 1.0.0 ([LINEAS_DE_VERSION.md](LINEAS_DE_VERSION.md)).

## Novedades de la preview.3

En cada tabla, la columna **Juegos** indica dónde está implementada la función (compatibilidad técnica, acreditada con pruebas automáticas y copias reales). La columna **Evidencia** indica lo comprobado jugando: una función implementada en un juego no está validada en él si la evidencia no lo dice.

### Editores de mapas y eventos

| Función | Juegos | Evidencia |
| --- | --- | --- |
| Orientación y visión de entrenadores, renderizado gráfico real, objetos, warps y activadores (PR #114–#117) | Platino (CPUE/1) | Aprobado en juego: orientación y visión de un entrenador (Ruta 202) y las tres operaciones de #117 (warp modificado, objeto oculto desplazado y activador ampliado). El renderizado gráfico tiene revisión manual, no prueba jugable. |
| Editor de mapas Gen6 y Gen7 y movimiento de NPC (PR #118–#121) | X/Y, OR/AS, USUM | Pruebas automáticas y revisión manual. |
| Orientación y visión de entrenadores (PR #122) | X/Y, OR/AS, Ultra Sol/Ultra Luna | Aprobado en juego solo en Ultra Luna (Ruta 1). |
| Añadir enfermera (PR #123, #130) | X/Y, OR/AS, Ultra Sol/Ultra Luna | Aprobado en juego en X (Ruta 2) y en Ultra Luna (Pueblo Lilii); Y, OR/AS y Ultra Sol sin prueba jugable. |
| Zonas de captura (PR #124–#127) y hierba visible (PR #128, #129) | Zonas: X/Y, OR/AS, Ultra Sol/Ultra Luna. Hierba visible: solo Ultra Sol/Ultra Luna | Zonas aprobadas en juego en X, Rubí Omega, Zafiro Alfa, Ultra Sol y Ultra Luna (un caso por juego); Y sin prueba jugable. Hierba visible aprobada en un caso en Ultra Luna. |
| Editor de mapas Gen4 (PR #131, #132) | Diamante (ADAE/5) y HeartGold (IPKE/0). Perla y SoulSilver no tienen perfil | Aprobado en juego: cinco comprobaciones en Diamante y cinco en HeartGold. |
| Editor de mapas Gen5 (PR #133–#135) y gráficos de edificios, árboles y estaciones de solo lectura (PR #136) | Negro (IRBO/0), Blanco (IRAS/0) y Blanco 2 (IRDO/0). Negro 2 no tiene perfil | Negro aprobado en juego (cuatro comprobaciones); Blanco y Blanco 2 sin prueba jugable. Los gráficos de #136 no tienen revisión jugable. |

### Mecánicas y CRO

| Función | Juegos | Evidencia |
| --- | --- | --- |
| **Caramelos Raros de uso múltiple** (PR #137, #139) | Rubí Omega, Ultra Sol / Ultra Luna. Zafiro Alfa no está admitido | Confirmado en juego en Rubí Omega, Ultra Sol y Ultra Luna. |
| **Convivencia de mentas con otros parches de `Bag.cro`** (PR #138): reconocimiento por anclas en lugar de huella del archivo completo | Ultra Sol / Ultra Luna | Confirmado en juego junto con Caramelos Raros. |
| **Habilidades especiales · Multitipo en otras especies** (PR #140), experimental | Ultra Sol / Ultra Luna | Confirmado en juego. |
| **Habilidades especiales · Disfraz en otras especies** (PR #141), experimental | Ultra Sol / Ultra Luna | Confirmado en juego con el instalador definitivo. |
| **Habilidades especiales · Sistema Alfa en otras especies** (PR #142), experimental; se activa por separado o junto con Multitipo, en cualquier orden | Ultra Sol / Ultra Luna | Confirmado en juego, solo y combinado con Multitipo. |

Las tres habilidades especiales están **desactivadas por defecto** y no asignan la habilidad a ningún Pokémon: solo cambian su comportamiento si la especie ya la tiene. Todas se registran en el historial, se deshacen con bytes exactos y se reproducen desde Global Template.

### Pokémon X/Y: mecánicas nativas, Player Level Caps y curva de Kalos

Todas las instalaciones nativas de X/Y comprueban el título y las partes del juego que modifican, se pueden combinar en cualquier orden, quedan en el Historial y se deshacen con bytes exactos. Funcionan también sobre proyectos ya randomizados cuando sus cambios son reconocidos; una modificación de código desconocida se rechaza con una explicación.

| Función | Juegos | Evidencia |
| --- | --- | --- |
| **Añadir recordador de movimientos** en el editor de mapas (PR #144), junto a «Añadir enfermera» | X, Y | Aprobado en juego en X y en Y (Ruta 2). |
| **Persistent Items** (PR #145): los objetos consumibles equipados se recuperan tras combates contra salvajes y entrenadores | X, Y | Aprobado en juego en X y en Y. No cubre combates en línea ni instalaciones. |
| **21 mentas** de naturaleza con sus **iconos** (PR #147, #150): cambian la naturaleza real del Pokémon y se consumen una unidad por uso | X, Y | Aprobado en juego en X (mentas e iconos) y en la validación de la integración. |
| **Mentas en tiendas y en el suelo**: opciones independientes para añadirlas a las tiendas y a los objetos visibles u ocultos, desactivadas por defecto | X, Y | Aprobado en juego (compra y uso). |
| **Player Level Caps** generalizado (PR #149, #150): diez límites por medallas, Alto Mando y Dianta, y nivel 100 tras el Salón de la Fama. Limita la experiencia (también Repartir Experiencia) y rechaza el Caramelo Raro sin consumirlo | X, Y | Aprobado en juego: primer límite, bloqueo de experiencia, Caramelo Raro, Repartir Experiencia, cambio por medallas y transición Alto Mando → Dianta → postgame. |
| **Sincronización con Trainer Level Caps**: los límites del jugador pueden tomarse de las reglas de Trainer Level Caps de la receta | X, Y | Pruebas automáticas y Batch real con rebuild. |
| **Nueva cronología de Kalos** para la curva de entrenadores: 125 entrenadores reubicados según su equipo original, suelos tras cada jefe en el arco del Team Flare y Calle Victoria, y rivales de Calle Victoria identificados | X, Y | Aprobado en juego: Elisa tras Corelia, gimnasio de Valeria, Molly y Mila, arco Flare, Ruta 21, Calle Victoria y sus rivales. |
| **Nivel mínimo 5** para los equipos de entrenadores escalados | X, Y | Aprobado en juego. |
| **Restaurar clases originales** de entrenador sin volver a randomizar sus equipos (Mecánicas) | X, Y | Aprobado en juego. |
| **Better Movesets con probabilidad configurable** («Probabilidad (%)»; −1 conserva la plantilla) | X, Y | Aprobado en juego. |
| **Tiendas ampliadas**: se actualizan los 26 punteros de tiendas de X/Y (antes solo el primero) y se reparan proyectos existentes desde Tiendas | X, Y | Aprobado en juego (inventarios ampliados). |
| **Global Template y Batch**: instalaciones de mentas, iconos, Persistent Items y Player Level Caps (`xy.player-level-caps`), mentas en tiendas o suelo, cronología y nivel mínimo también en el motor del Batch | X, Y | Batch real con rebuild y reextracción en X e Y. |

Las aprobaciones de la integración (PR #150) cubren 20 casos comprobados por el propietario. Son funcionales: no indican en qué título se comprobó cada caso, así que no equivalen a una validación jugable independiente en X y en Y. La compatibilidad con ambos títulos está acreditada con pruebas automáticas y con Batch, rebuild y reextracción de copias reales.

**Correcciones de compatibilidad y estabilidad en X/Y:**

- Un Batch con instalaciones nativas y entrenadores ya no aborta la mitad de sus ROM por una semilla aleatoria negativa.
- El motor del Batch aplicaba mal las reglas «Ace» sin multiplicador de nivel y podía dejar equipos completos a nivel 1.
- Las extracciones de HackingToolkit3DS con dos cabeceras (`HeaderNCCH0.bin` y `HeaderNCCH.bin`) se reconocen sin modificar ninguna.
- El recordador y Persistent Items ya no ocultan su botón en proyectos randomizados con cambios reconocidos; los hashes CRO/CRR obsoletos se reparan en la misma operación reversible.
- «Movimientos mejorados» en Gen6 ya no queda anulado por un archivo opcional vacío.
- La randomización de clases de entrenador queda desactivada por defecto en los proyectos X/Y nuevos.

## Riesgos y pruebas pendientes

- Sistema Alfa: Multiataque, cambio de Memoria en combate y Truco/Desarme en otras especies no están detallados por separado.
- Disfraz y Multitipo no cambian formas ni modelos de especies distintas de Mimikyu y Arceus.
- X/Y: la validación jugable es por casos, en emulador; no acredita una partida completa, consola ni juego en línea.
- X/Y: mentas y Persistent Items solo admiten los textos de los volcados acreditados. Un volcado de X con otro texto inglés se rechaza para esas dos funciones; Player Level Caps sí lo admite.
- X/Y: siete entrenadores con el mismo equipo original que otros (o sin identificar) conservan su posición anterior en la curva de Kalos.
- X/Y: falta una referencia verdaderamente limpia de Pokémon Y para acreditar del todo las comprobaciones con archivos reales de Y.
- Las limitaciones de la preview.2 siguen vigentes (Mega Ability Sync, perfiles, ROM reconstruidas); ver sus notas y [LIMITACIONES_ESTABLE.md](LIMITACIONES_ESTABLE.md).
- Trabaja siempre con copias y respalda tus partidas.

@DISTRIBUTION_WORKFLOW@
