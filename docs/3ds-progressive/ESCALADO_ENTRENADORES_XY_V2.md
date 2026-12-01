# Escalado de entrenadores X/Y, versión 2 (cronología de Kalos por evidencias)

Versión 2 de «Escalado según la cronología de la historia» para Pokémon X/Y. Sitúa a cada entrenador en la historia por evidencias (walkthrough, mapas del juego, requisitos de acceso) y no por su nivel original, y calcula el equipo completo dentro de la ventana disponible. Sol/Luna, Ultra Sol/Ultra Luna, Rubí Omega/Zafiro Alfa, Nintendo DS y Espada/Escudo no cambian.

## 1. Diagnóstico de la versión 1

- **Cronología.** `XY.json` se generó con la guía de WikiDex: solo 285 de 747 entrenadores quedaban situados por la guía; el resto se colocaba en la ventana de su **nivel original**. Las zonas a las que se llega más tarde o sin guía (Ruta 12, Bahía Azul, Ruta 13, Ruta 15 y siguientes, arco del Team Flare, Calle Victoria) caían en ventanas equivocadas, y `xy_audit.py` las corregía por zonas. Siete firmas quedaban sin asignar.
- **Algoritmo.** Cada miembro se desplazaba con la misma diferencia que el ace (`nivel + objetivo − ace`). Con dispersiones grandes y ventanas bajas, algunos miembros quedaban muy por debajo del jefe anterior; el mínimo 5 lo tapaba en lugar de evitarlo. La primera ventana empezaba en el ace más bajo **del proyecto actual**, que cambia en un proyecto ya randomizado.
- **Medida.** Juzgando cada entrenador con la cronología nueva, la versión 1 deja entre 18 y 60 entrenadores con el ace por debajo del cap del jefe recién vencido (menos la separación), según la configuración de caps (§5).

USUM ya funcionaba porque usa una tabla manual auditada (etapa y posición por ID, opcionales fuera del denominador, el equipo conserva su dispersión). La versión 2 de X/Y reutiliza esa arquitectura con una tabla generada de forma reproducible.

## 2. Cronología de Kalos (`pk3DS.Core/Story/XY.v2.json`)

Generada con `tools/story-chronology/xy_chronology.py` (procedencia por entrenador en `xy_v2_provenance.csv`):

1. **Walkthrough de Bulbapedia** (*Walkthrough:Pokémon X and Y*, partes 1–17): cada combate en orden, con especie (número nacional) y nivel exactos, incluidos combates múltiples y las variantes de inicial del rival. Líderes, Alto Mando y Dianta dividen la secuencia en las diez ventanas.
2. **Mapas del juego** (extracción de X, solo lectura): un NPC con script 3000 + n es el entrenador n (comprobado con los entrenadores del gimnasio de Novarte, zona 56: IDs 39, 40 y 48). Se obtienen 231 entrenadores con zona y nombre de lugar (inglés y español). Separan equipos idénticos y sitúan a los que el walkthrough no lista.
3. **Requisitos de acceso del walkthrough**: los divisores «Requires Surf/Waterfall» trasladan el entrenador al punto donde se obtiene esa MO (Surf: Yantra; Cascada: Ruta 19). La Ruta 22 es accesible desde Ciudad Novarte, salvo el tramo tras Surf y Cascada. En el Château de batalla, los Duques, el Alto Mando y Dianta solo aparecen tras la Campeona, y los líderes tras vencerlos en la historia y alcanzar el rango de Marqués.
4. **WikiDex** (perfil versión 1, guía *Guía de Pokémon X y Pokémon Y*): solo se usa como contraste y para los entrenadores que ninguna de las fuentes anteriores sitúa.

El nivel original solo es evidencia auxiliar: se informa cuando contradice la ubicación. Las ventanas del rango del Château se ganan por puntos y se deciden con él.

| Confianza | Entrenadores | Significado |
|---|---:|---|
| A | 407 | Walkthrough con combate único, o confirmado por el mapa |
| B | 48 | Una fuente independiente: variantes del rival con un nivel distinto en el walkthrough, rangos iniciales del Château |
| C | 33 | Equipos idénticos en la misma ventana, rangos del Château por puntos o acceso posterior deducido del nivel |
| D | 259 | Sin evidencia de ubicación: registros sin uso, duplicados, restaurantes y otras instalaciones. Conservan la ventana de la versión 1 y se marcan |

- **Firmas sin asignar en la versión 1:** Amancio (152, Ruta 12), Dean (429, Ruta 15), Gabrielle (398, Gruta Helada) y Harry (171, gimnasio de Fluxus) quedan identificados por walkthrough y mapa. Mable (346), el Golbat del laboratorio (311) y el Scrafty de la guarida (552) comparten equipo con otros registros (314, 553 y 610). Los dos registros de cada pareja caen en la misma ventana, así que la ambigüedad no cambia su nivel.
- **Cambios de ventana respecto a la versión 1:** 116, por ejemplo:
  - Bahía Azul (98, 482, 483, 524): de la ventana del Alto Mando a la de Amaro.
  - Ruta 13 y Central de Kalos: de Corelia a Lem.
  - Ruta 14: a Valeria.
  - Rival de Témpera: a Amaro.
  - Cueva Desenlace, Luminalia del postgame y Château Duque+: pasan al postgame.
- **Opcionales:** los 70 entrenadores del Château anteriores al postgame se sitúan, pero no cuentan como posiciones de su ventana (como los opcionales de USUM).
- **Suelos auditados:** se conservan los 59 de la versión 1 (arco Flare, Ruta 21 y Calle Victoria).

## 3. Algoritmo (`TrainerStoryProfile`, versión 2)

- **Ventana** (`Window`): solo depende de los caps configurados. El fin queda «separación» niveles por debajo del cap del jefe siguiente y siempre por debajo de él. El inicio es el cap del jefe anterior. La primera ventana empieza en el nivel registrado en el perfil (3, el ace original más bajo situado por evidencia), no en los niveles del proyecto. Cada relación entre caps es explícita:
  - **Rising:** cap siguiente mayor que el anterior.
  - **Narrow:** sin margen por la separación; la ventana se queda en el cap anterior.
  - **Equal:** caps iguales; la ventana queda a «separación» niveles por debajo de ellos.
  - **Decreasing:** cap siguiente menor; la ventana queda por debajo del cap siguiente.
- **Objetivo** (`TargetV2`): posición del entrenador en su ventana con la curva configurable (1,6 por defecto). Los jefes toman su cap configurado. Sin regla, el jefe, el postgame y los entrenadores fuera de la cronología no cambian.
- **Equipo** (`DistributeTeam`): el ace va al objetivo y cada miembro mantiene su distancia al ace. Si la dispersión no cabe por encima del suelo de miembros, se comprime en proporción y conserva el orden. Con el mismo número de Pokémon se usa la dispersión **original** registrada en el perfil, también en un proyecto ya randomizado; si cambió el tamaño del equipo, la actual.
- **Suelo de miembros** (`MemberFloor`): el inicio de la ventana menos max(2, separación). En la primera ventana y en los suelos auditados, el propio inicio.
- **Mínimo 5:** se conserva como protección defensiva en X/Y. Sin ella, la versión 2 no baja de 3, el ace original más bajo de la primera ventana; nunca 1.
- **Sin cambios:** reglas con cap positivo (nivel exacto), «Ace» (0) siguiendo la cronología, curva y separación configurables, multiplicador de nivel y postgame. Los niveles se fijan antes de Progressive BST, las evoluciones y los movimientos.

## 4. Compatibilidad y configuración

- **Plantilla de entrenadores:** nuevo campo `LevelCaps.StoryScalingVersion` (`1` o `2`; otro valor se rechaza al validar). Viaja dentro del nodo `Trainer` de Global Template, historial portátil, perfiles y Batch (motor WinForms), que conservan el JSON completo.
- **Reproducción de recetas:** una plantilla, receta o historial sin el campo reproduce la versión 1 con `XY.json` y el algoritmo anterior, sin cambios. Los ajustes nuevos de X/Y usan la versión 2.
- **Interfaz:** en «Política global de Level Caps» de X/Y aparece «Versión del escalado por cronología · 1 = anterior, 2 = Kalos V2». En otros juegos no se muestra y no se guarda.
- **Reconocimiento:** la versión 2 se activa por estructura (785 registros y todos los entrenadores del perfil con equipo), tanto en proyectos originales como en proyectos ya randomizados. Un romhack con otra plantilla de entrenadores vuelve al escalado por nivel.
- **Sin cambios:** Player Level Caps y sus payloads ARM, USUM, Sol/Luna, Rubí Omega/Zafiro Alfa (perfiles versión 1), Nintendo DS y Espada/Escudo.

## 5. Validación

| Prueba | Clase | Resultado |
|---|---|---|
| `--requested-only` (`TrainerStoryV2Checks`) | Sintética | 174 comprobaciones superadas. Incluyen ventanas Rising/Narrow/Equal/Decreasing, modelo de equipo, suelos, opcionales, perfil inválido, plantilla y casos conocidos del perfil |
| `--xy-scaling-report` | Datos reales en memoria; las fuentes no se escriben (SHA-256 de `trpoke` comprobado antes y después) | 81/81 en X original y en una copia de Y ya randomizada y re-nivelada, con 5 configuraciones de caps |
| `--xy-curve-probe` | Datos reales en memoria, versión 1 | 60/60: el escalado anterior no cambia |

Comparación con `--xy-scaling-report` y `tools/story-chronology/xy_report.py`. Configuraciones:

- **propietario:** 16/30/37/45/47/52/65/78/82/85.
- **originales:** 12/25/32/34/37/42/48/59/65/68.
- **bajos:** 10/18/24/28/31/35/40/46/52/55.
- **altos:** 20/34/42/50/55/60/70/80/88/92.
- **iguales-decrecientes:** 15/25/25/24/30/31/40/38/50/55.

| Configuración | Entrenadores escalados | Cambian | Ace bajo el jefe anterior v1 → v2 | Miembros < cap anterior − 2 v1 → v2 | Bajados a 5 desde > 5 v1 → v2 | v2 sin mínimo: miembros < 5 |
|---|---:|---:|---|---|---|---:|
| propietario | 594 | 414 | 52 → 0 | 59 → 0 | 0 → 0 | 15 |
| originales | 594 | 361 | 48 → 0 | 50 → 0 | 0 → 0 | 16 |
| bajos | 594 | 330 | 57 → 0 | 60 → 0 | 1 → 1 | 28 |
| altos | 594 | 415 | 60 → 0 | 60 → 0 | 0 → 0 | 15 |
| iguales-decrecientes | 594 | 273 | 18 → 0 | 61 → 42 | 0 → 0 | 15 |

- **Ventanas sin margen:** en «iguales-decrecientes» los miembros bajo el cap anterior son intencionados: las ventanas Equal y Decreasing quedan por debajo del jefe anterior para no superar al siguiente.
- **Miembros < 5 sin el mínimo:** todos están en la primera ventana y su nivel original ya era 1–5.
- **Proyecto ya randomizado:** la Y jugada obtiene los mismos niveles que la X original en todos los entrenadores con equipo del mismo tamaño.

Casos señalados (configuración del propietario):

| ID | Entrenador · lugar | Ventana v1 → v2 | Original | v1 | v2 |
|---|---|---|---|---|---|
| 152 | Amancio · Ruta 12 | Corelia → Amaro | 29/27 | 33/31 | 37/35 |
| 429 | Dean · Ruta 15 | Lem → Ástrid | 37/38/39 | 43/44/45 | 51/52/53 |
| 552 | Scrafty · Guarida Flare | Ástrid → Édel | 48 | 53 | 68 |
| 151 | Elisa · Ruta 12 | Amaro → Amaro | 27/29 | 35/37 | 35/37 |
| 248 | Janelle · gimnasio de Valeria | Valeria → Valeria | 37/37/37 | 48/48/48 | 48/48/48 |
| 403 | Molly y Mila · Ruta 15 | Ástrid → Ástrid | 40/40 | 53/53 | 53/53 |
| 344 | Amapola 2 · Laboratorios Lysson | Édel → Édel | 46/48 | 65/65 | 65/66 |
| 341 | Rival · Calle Victoria | Alto Mando → Alto Mando | 57/57/58/59/61 | 78/78/78/78/79 | 78/78/78/79/80 |
| 98 | Bahía Azul | Alto Mando → Amaro | 27/29 | 78/80 | 37/39 |
| 65 | Ruta 22, tras Surf y Cascada | Corelia → Édel | 31 | 35 | 72 |
| 308 | Recluta · Ruta 13 | Corelia → Lem | 31/33 | 31/33 | 43/45 |
| 272 | Duque Tileo · Château | Édel → postgame | 55/55/55 | 75/75/75 | 55/55/55 |

Reproducir:

```
dotnet 3DS.Progressive.Tests.dll --xy-scaling-report <salida> <extracción X> [<otra extracción X/Y>]
python -I tools/story-chronology/xy_report.py <salida> <nombre de la extracción> tools/story-chronology/xy_v2_provenance.csv <informe.md>
```

## 6. Limitaciones

- **Sin prueba en juego:** no se ha probado la progresión en una partida y no se reconstruyó ninguna ROM.
- **Entrenadores D:** 259 conservan la ventana por nivel de la versión 1, por ejemplo restaurantes de Luminalia, combates de instalaciones y registros sin uso.
- **Château:** sus rangos por puntos (Conde y Marqués regulares) se sitúan con el nivel del rango como evidencia auxiliar.
- **Walkthrough:** el combate del rival en la Fábrica de Poké Balls figura con un nivel distinto al del juego (Absol 39 frente a 37). Se emparejó por especies con un margen de 2 niveles por Pokémon (confianza B).
- **Curva:** sigue configurándose en el diálogo de Level Caps y no viaja en la plantilla, como antes.
