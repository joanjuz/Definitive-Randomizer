# Análisis de una ROM ya hecha

Perfiles → «Crear desde una ROM…». Compara una ROM terminada de Pokémon de sexta o séptima generación de 3DS (X/Y, Rubí Omega/Zafiro Alfa, Sol/Luna, Ultrasol/Ultraluna), hecha con cualquier herramienta, con el mismo juego limpio y crea un perfil para repetirla. La ROM y el juego limpio solo se leen.

## Entradas

- **ROM**: carpeta extraída, `.3ds`/`.cxi` descifrado (se extrae a una carpeta nueva) o el proyecto abierto.
- **Juego limpio**: el proyecto abierto si está limpio; si no, el último usado o el que se elija. Se reconoce por las huellas de sus tablas (`CleanReference`). Una versión desconocida solo se admite si se declara limpia, y una copia con cambios conocidos se rechaza siempre.

## Dos perfiles

- **Copia fiel**: cada tabla incluida deja los mismos valores que la ROM. Son operaciones `analysis.values` ([PROFILE_V2.md](../contracts/PROFILE_V2.md)), sin sorteo.
- **Misma estructura**: cada apartado se mantiene, se randomiza o no se incluye. Al randomizar, primero se escriben los valores de la ROM y después se sortea encima, así que se conserva lo que la caracteriza. En Gen7, las MT, los tutores y las tiendas se sortean en cada aplicación, no con la semilla del borrador. Se conservan niveles, métodos de evolución, tamaño de los equipos, IA, precios o surtido.

`RuleInference` propone la elección. Solo propone randomizar con confianza alta; el resto se mantiene y se puede cambiar a mano. Las reglas se deducen por estadística de los valores, no se leen de la herramienta original, y la semilla no se recupera. Si la ROM conserva su historial de Definitive Randomizer, «Usar su historial» da las operaciones originales.

## Lo que no se repite

Modelos, textos, mapas, scripts y código son contenido del juego y no viajan en un perfil. Tampoco los registros que la ROM añade a una tabla (formas o zonas nuevas) ni los valores que el editor rechaza. El informe los enumera uno a uno y cada archivo distinto aparece como igual, incluido en parte o no incluido.

## Límites

- El perfil solo se aplica a un juego limpio de la misma edición, y la ROM y la base tienen que ser de la misma pareja de juegos.
- Los tutores (movimientos y precios) solo existen en ORAS y en Ultrasol/Ultraluna.
- Una ROM de séptima generación puede llevar fusionada una actualización oficial: sus módulos de código distintos aparecen como no incluidos y el perfil se aplica al juego sin actualizar.
- En Gen7 el perfil repite los objetos y especies de las tiendas, encuentros y recogibles; una tienda acortada por otra herramienta se reconstruye con el formato del editor.
- En ORAS, la ROM puede abrir los intercambios sin cambiar la lista del PC. La copia fiel la repite tal cual y el informe lo avisa.
- El rival inicial de Ultrasol/Ultraluna lleva un solo Pokémon al sortear los entrenadores: es una protección del randomizador.
- DS no está incluido.
- Se valida por archivos, no en el juego.

## Espada y Escudo

Perfiles → «Crear desde un mod…». La entrada es una carpeta con `romfs` o `exefs`, o la que reúne varias (`SwitchRomAnalysis.Layers`); si dos traen el mismo archivo, vale la última por orden de nombre y el informe lo avisa. La base es la extracción del proyecto abierto si está limpia (huellas de la 1.3.2, iguales en las dos ediciones) u otra que se elija.

- El análisis trabaja con una copia temporal de las tablas, nunca con el original. `exefs/main`, textos, scripts y gráficos aparecen como no incluidos.
- El perfil usa las operaciones `nx.*` ([SWSH_PROFILE_V2.md](../contracts/SWSH_PROFILE_V2.md)). Los entrenadores, las evoluciones y las MT viajan como registros enteros, porque un mod puede cambiar el tamaño de un equipo o añadir evoluciones.
- La configuración del módulo de ejecución (`config/swsh-mods-exl/config.toml`) se convierte en `nx.runtime.options`. La lista de especies se limita a las que están en el juego y la semilla es la de cada ejecución.
- Si una especie tiene en el mod una forma que no existe, el perfil usa la normal.
- Las tablas que otra herramienta escribe de nuevo se comparan por valores, no por bytes, y el informe lo dice.
- «Misma estructura» escribe primero equipos, niveles y métodos (`nx.tables.layout`) y sortea encima.

Pruebas de Espada/Escudo: `--swsh-rom-analysis-only` y `--swsh-rom-analysis-real`.

Pruebas de 3DS: `--rom-analysis-only` y `--rom-analysis-real` en [RUNNER_PRUEBAS.md](RUNNER_PRUEBAS.md).
