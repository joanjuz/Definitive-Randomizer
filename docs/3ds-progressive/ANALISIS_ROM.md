# Análisis de una ROM ya hecha

Perfiles → «Crear desde una ROM…». Compara una ROM terminada de Pokémon X, Y, Rubí Omega o Zafiro Alfa, hecha con cualquier herramienta, con el mismo juego limpio y crea un perfil para repetirla. La ROM y el juego limpio solo se leen.

## Entradas

- **ROM**: carpeta extraída, `.3ds`/`.cxi` descifrado (se extrae a una carpeta nueva) o el proyecto abierto.
- **Juego limpio**: el proyecto abierto si está limpio; si no, el último usado o el que se elija. Se reconoce por las huellas de sus tablas (`CleanReference`). Una versión desconocida solo se admite si se declara limpia, y una copia con cambios conocidos se rechaza siempre.

## Dos perfiles

- **Copia fiel**: cada tabla incluida deja los mismos valores que la ROM. Son operaciones `analysis.values` ([PROFILE_V2.md](../contracts/PROFILE_V2.md)), sin sorteo.
- **Misma estructura**: cada apartado se mantiene, se randomiza o no se incluye. Al randomizar, primero se escriben los valores de la ROM y después se sortea encima, así que se conserva lo que la caracteriza: niveles, métodos de evolución, tamaño de los equipos, IA, precios o surtido.

`RuleInference` propone la elección. Solo propone randomizar con confianza alta; el resto se mantiene y se puede cambiar a mano. Las reglas se deducen por estadística de los valores, no se leen de la herramienta original, y la semilla no se recupera. Si la ROM conserva su historial de Definitive Randomizer, «Usar su historial» da las operaciones originales.

## Lo que no se repite

Modelos, textos, mapas, scripts y código son contenido del juego y no viajan en un perfil. Tampoco los registros que la ROM añade a una tabla (formas o zonas nuevas) ni los valores que el editor rechaza. El informe los enumera uno a uno y cada archivo distinto aparece como igual, incluido en parte o no incluido.

## Límites

- El perfil solo se aplica a un juego limpio de la misma edición, y la ROM y la base tienen que ser de la misma pareja de juegos.
- Los tutores (movimientos y precios) solo existen en ORAS.
- En ORAS, la ROM puede abrir los intercambios sin cambiar la lista del PC. La copia fiel la repite tal cual y el informe lo avisa.
- Sol/Luna, Ultrasol/Ultraluna, Espada/Escudo y DS no están incluidos.
- Se valida por archivos, no en el juego.

Pruebas: `--rom-analysis-only` y `--rom-analysis-real` en [RUNNER_PRUEBAS.md](RUNNER_PRUEBAS.md).
