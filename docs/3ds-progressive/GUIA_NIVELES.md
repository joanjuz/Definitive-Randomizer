# Guía de niveles (juegos 3DS)

Archivo de texto con los niveles que hacen falta para planificar una partida (Nuzlocke, topes de nivel): hitos, entrenadores importantes y jefes, tótems y los topes de nivel del jugador instalados. Se lee del proyecto tal como está, no del plan del perfil. Solo contiene niveles y nombres de combate: ninguna especie, movimiento ni objeto.

## Cuándo se genera

- **Gestor de perfiles** (oficiales y de usuario): tras una aplicación correcta se guarda `level-caps.txt` en la raíz del proyecto, junto a `RomFS` y `ExeFS`, y el aviso final ofrece abrirlo. Cada aplicación lo reemplaza. Al deshacer o rehacer una aplicación, se regenera con el perfil vigente más reciente o, si no queda ninguno, se borra.
- **Batch por perfil**: `<nombre>_<NN>_level-caps.txt` junto a cada ROM generada, leído de la copia de esa ROM antes de reconstruirla. Nunca reemplaza un archivo existente. El informe del lote (`*_profile-batch.json`) no cambia.
- **Exportar guía de niveles…**: botón junto a «Exportar registro…» (Herramientas ROM) y acción de la paleta (Ctrl+K), cuando quieras. Pide dónde guardarla.

## Reglas

- Solo lectura: no cambia bytes del juego, historial, cobertura ni semillas. No forma parte de Profile V2 ni del historial.
- No entra en la ROM: está fuera de `RomFS` y `ExeFS`, que son lo único que reconstruyen Rebuild y Batch y lo único que cuenta la huella del contenido.
- Un fallo al generarla no hace fallar la aplicación del perfil ni la ROM del lote: se informa y nada más.
- Texto en español, UTF-8 sin BOM.

## Contenido

1. **Cabecera**: juego (edición identificada por el Title ID; si no se identifica, la familia), origen (gestor, Batch con el número de ROM o exportación manual), perfil (nombre; versión del catálogo y complementos elegidos si es oficial), semilla maestra, fecha y versión de la aplicación. La exportación manual indica el último perfil aplicado según el historial, que no guarda su nombre ni su semilla.
2. **Hitos**: las ventanas de la cronología que terminan en un entrenador (líderes, kahunas, Alto Mando, campeón), en orden de historia, con el nivel del as (último Pokémon del equipo) y el nivel máximo del equipo.
3. **Entrenadores importantes y jefes** que no son hito, bajo la ventana en la que la cronología los sitúa («Antes de: …»), con el nivel del as y el máximo si es mayor. Las variantes de un mismo combate (por inicial o edición) comparten una línea. Los que la cronología sitúa por su nivel original, y no por el recorrido de la historia, llevan «≈»: su lugar es aproximado (la tabla de Ultra Sol/Ultra Luna está auditada y no tiene ninguno). Los que la cronología sitúa tras el campeón van aparte; los que no sitúa van en «Sin lugar en la cronología», por número y sin orden de historia.
4. **Tótems**: X/Y y Rubí Omega/Zafiro Alfa dicen que no tienen. Sol/Luna los listan en el orden de su tabla de encuentros estáticos e indican que su cronología no los sitúa entre los entrenadores. Ultra Sol/Ultra Luna, en el orden de su tabla de historia, con Ultra Necrozma aparte como combate de techo y los tótems del postgame al final. La primera prueba de la otra edición se omite cuando el Title ID la identifica.
5. **Topes de nivel del jugador**: si Player Level Caps está instalado (X/Y y Ultra Sol/Ultra Luna), cada tope tal como está en el juego: por número de medallas en X/Y y por condición, en orden, en Ultra Sol/Ultra Luna. Si no, una línea que lo dice; también si está instalado a medias o en un formato anterior.

Cada parte se lee por separado: si una no se puede leer, la guía lo dice en esa parte y escribe las demás.

## Fuentes

- Orden de historia: `TrainerStoryProfile` (`XY.v2`, `ORAS`, `SM`) y, en Ultra Sol/Ultra Luna, la tabla auditada del motor de entrenadores (`USUMTrainerStoryPoints` y sus hitos de entrenador y de estático).
- Importantes y jefes: las listas del motor de entrenadores (clasificación de Universal Pokémon Randomizer ZX).
- Niveles: el editor de entrenadores (`GameTrainerService.Teams`) y el de encuentros estáticos.
- Topes: el inspector del parche de X/Y (`Gen6XYPlayerCapsPatch.Inspect`) y el bloque `playerLevelCaps` de Definitive Game Data en Ultra Sol/Ultra Luna.

## Archivos

- `3DS.Progressive.App/Services/LevelGuide.cs`: modelos por familia, composición y lectura del proyecto.
- `3DS.Progressive.App/LevelGuideUi.cs`: aviso con «Abrir guía de niveles».
- `ProfileManagerView.cs`, `Services/ProfileBatch.cs`, `ProfileBatchView.cs`, `SystemsView.cs` y `MainWindow.Navigation.cs`: los tres puntos de generación.

## Validación

- `--level-guide-only` (sintética): por familia, orden de hitos, importantes bajo su ventana, marca «≈», entrenadores sin lugar, tótems, partes ausentes, cabecera y topes instalados o ausentes; proyectos sintéticos leídos sin especies, movimientos ni objetos, sin cambiar bytes ni historial, con los niveles comparados con las tablas decodificadas de los GARC; nombres y escritura del archivo.
- `--profile-manager-only` y `--profile-batch-only` comprueban que la guía se escribe tras aplicar y junto a cada ROM, y que un fallo al escribirla no deshace la aplicación.
- `--official-catalog-manager` (real) compara, en cada título, la guía con las tablas guardadas. Para conservar las guías generadas fuera del repositorio, define `DR_LEVEL_GUIDE_EVIDENCE` con una carpeta.
