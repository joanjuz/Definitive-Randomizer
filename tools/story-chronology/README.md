# Cronología de la historia (WikiDex)

Genera `pk3DS.Core/Story/<juego>.json`, la cronología que usa «Escalado según la cronología de la historia (WikiDex)» en XY, ORAS, Sol/Luna, Diamante/Perla, Platino, HeartGold/SoulSilver, Negro/Blanco, Negro 2/Blanco 2 y Espada. USUM conserva su tabla auditada a mano en `SMTE`.

## Cómo se construye

1. **Orden de los lugares.**
   - Se leen las guías de WikiDex (`Guía de Pokémon …`) por la API, con sus subpáginas en el orden del índice.
   - Cada sección aporta el lugar de su encabezado. Los enlaces del texto solo cuentan cuando el encabezado no es un lugar, porque también apuntan hacia delante.
2. **Entrenadores de cada lugar.**
   - Se toman las plantillas `TE/Entrenador` (especie y nivel de cada Pokémon) de las páginas de lugar; las páginas de personaje se excluyen.
   - Las ediciones se detectan por coincidencias.
3. **Emparejamiento.** Cada entrenador del juego se empareja por su equipo exacto (especies y niveles), que no depende del idioma.
4. **Hitos.**
   - Son el líder (su combate en la página de su Gimnasio o Estadio; si no la tiene, el de menor ID por debajo del combate final), el Alto Mando y el Campeón, o el combate final: Ghechis en Negro/Blanco, Kukui en Sol/Luna y Lionel en Espada.
   - Las variantes de versión o inicial forman un solo hito.
5. **Ventana de cada entrenador.**
   - Se usa la del lugar donde aparece, acotada por los líderes situados en su gimnasio.
   - Decide su nivel original cuando la guía no lo sitúa, cuando lo sitúa en una zona que solo se alcanza más tarde (Surf, Fuerza…) o cuando es incoherente.
   - Por encima del Alto Mando sin lugar en la historia, o tras el combate final, es postgame y no se escala.

## Correcciones auditadas de X/Y

`xy_audit.py` corrige la ventana de las zonas que la guía no sitúa y que el nivel original ubicaba antes de su jefe real (Ruta 12 y gimnasio de Témpera, gimnasio de Fluxus, Ruta 15 y siguientes, arco del Team Flare, Ruta 21 y Calle Victoria con las seis variantes del rival). Identifica cada entrenador por su equipo original; una firma ambigua se informa y no se cambia. Los entrenadores de las zonas inmediatamente posteriores a un jefe (arco Flare, Calle Victoria) se listan en `floors`: su equipo completo no baja del cap del jefe anterior. `generate.py` lo aplica al generar `XY`; para corregir un perfil existente:

```
python -I xy_audit.py ../../pk3DS.Core/Story/XY.json dumps/X.json informe.md
```

## X/Y, versión 2 (`XY.v2.json`)

`xy_chronology.py` genera la cronología de Kalos de la versión 2 sin decidir la etapa por el nivel original (detalle en `docs/3ds-progressive/ESCALADO_ENTRENADORES_XY_V2.md`):

- `bulbapedia.py`: lee el walkthrough de Bulbapedia (*Walkthrough:Pokémon X and Y*, partes 1–17) por la API, con caché en `cache/` (o `STORY_CACHE`). Extrae cada combate en orden con su equipo (número nacional y nivel), los requisitos de acceso de cada tabla («Requires Surf»…) y dónde se obtiene cada MO.
- `xy_rom.py`: lee, solo para consulta, la extracción de X/Y. Obtiene el entrenador de cada NPC (script 3000 + ID) y el nombre de lugar de su zona en inglés y español.
- `xy_chronology.py`: cruza walkthrough, mapas, requisitos y el perfil de la versión 1 (WikiDex). Escribe `XY.v2.json` y la procedencia de cada entrenador con su confianza A–D (`xy_v2_provenance.csv`).
- `xy_report.py`: resume los CSV de `--xy-scaling-report` (original, versión 1 y versión 2) con la procedencia.

```
dotnet 3DS.Progressive.Tests.dll --trainer-dump <extracción X> dumps/X.json
python -I xy_chronology.py <extracción X> dumps/X.json ../../pk3DS.Core/Story/XY.json ../../pk3DS.Core/Story/XY.v2.json xy_v2_provenance.csv
dotnet 3DS.Progressive.Tests.dll --xy-scaling-report <salida> <extracción X> [<otra extracción X/Y>]
python -I xy_report.py <salida> <nombre de la extracción> xy_v2_provenance.csv <informe.md>
```

`XY.json` (versión 1) no se regenera: las plantillas sin versión siguen reproduciéndolo.

## Diamante Brillante y Perla Reluciente (`BDSP.json`)

`bdsp_chronology.py` sitúa a cada entrenador por la guía de Bulbapedia (*Walkthrough:Pokémon Brilliant Diamond and Shining Pearl*, partes 1–30, en `STORY_CACHE`) y por el mapa donde está. Los que piden Surf, Treparrocas u otro requisito van a la etapa en que se alcanzan. Las revanchas se sitúan por nivel y figuran en `optional`: se escalan, pero no cuentan en las posiciones de su ventana.

```
dotnet 3DS.Progressive.Tests.dll --trainer-dump <extracción 1.3.0> dumps/BD.json
python bdsp_chronology.py dumps/BD.json ../../pk3DS.Core/Story/BDSP.json informe.tsv
```

## Cronología por accesibilidad (`<juego>.v2.json`)

`access_chronology.py` pone a cada entrenador en el primer punto de la historia en que se puede llegar a él. Parte del walkthrough de Bulbapedia y de los mapas del volcado, y aplica las reglas de `access_rules.py`: qué abre cada lugar y por qué. Una regla gana a la guía y al mapa. Los jefes y los caps se copian de `<juego>.json`, que no se modifica.

```
python access_chronology.py DP dumps/D.json --report informe.txt
```

- **Juegos:** DP, Pt, HGSS, BW, B2W2, ORAS, SM, SWSH y BDSP. La tabla de USUM está en `SMTE` (`USUMAccessStoryPoints`) y `XY.v3.json` es la versión 2 con la Cueva Desenlace en su sitio.
- **Salida:** el JSON y `provenance/<juego>.csv`, con la etapa anterior, la fuente y el motivo de cada entrenador.
- **Informe:** lista lo que conviene revisar: niveles muy por debajo o por encima de su ventana y combates de la guía sin entrenador.

## Uso

```
dotnet 3DS.Progressive.Tests.dll --trainer-dump <extracción 3DS | ROM .nds | extracción de Espada> dumps/<nombre>.json
python -I generate.py <carpeta de salida> Pt DP HGSS BW B2W2 XY ORAS SM SWSH
```

- **Volcados que espera `generate.py`:** en `dumps/` (o `STORY_DUMPS`), con los nombres `D, Pt, HG, B, W2, X, OR, Sol, UltraSol, Sw` y extensión `.json`.
- **Caché:** las páginas de WikiDex se guardan en `cache/` (o `STORY_CACHE`).
- **Sin versionar:** los volcados y la caché no se versionan (`.gitignore`).
- **Fuentes de solo lectura:** el volcado solo lee la extracción o la ROM.

`--story-probe <fuentes…>` aplica el escalado en memoria a juegos reales y comprueba tres cosas: cada entrenador situado queda por debajo del nivel final de su siguiente jefe, sigue el orden de la guía y el postgame no cambia.
