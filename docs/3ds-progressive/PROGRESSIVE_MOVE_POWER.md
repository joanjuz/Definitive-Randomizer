# Progressive Move Power (entrenadores 3DS)

Opción del randomizador de entrenadores para X/Y, Rubí Omega/Zafiro Alfa, Sol/Luna y Ultra Sol/Ultra Luna. Limita la potencia de los movimientos ofensivos de cada Pokémon de entrenador según su **nivel final**, siguiendo la filosofía de Progressive BST. Evita, por ejemplo, que un Pokémon del primer gimnasio reciba V de Fuego.

Está **desactivada por defecto**. No se aplica a Nintendo DS ni a Espada/Escudo.

## Dónde está

- Vista WPF de Entrenadores → pestaña «Movimientos y reglas» → «Progressive Move Power». La casilla activa la opción; la tabla aparece debajo cuando está activada.
- La tabla permite añadir (divide el intervalo seleccionado), quitar (lo fusiona con su vecino), importar y exportar CSV y restaurar los valores iniciales.
- Randomizado guiado y Global Template muestran la casilla con el resto de opciones de entrenadores; usan la tabla guardada en la configuración de entrenadores o, si no hay ninguna, la inicial.

## Tabla

Columnas: nivel mínimo, nivel máximo, potencia mínima y potencia máxima. Valores iniciales:

```
MinLevel,MaxLevel,MinPower,MaxPower
1,10,1,55
11,16,1,65
17,23,1,75
24,30,1,85
31,37,1,95
38,47,1,110
48,52,1,120
53,65,1,140
66,78,1,160
79,100,1,250
```

Validación (al editar, importar, guardar y cargar un template):

- Los niveles van de 1 a 100, sin huecos ni solapamientos, empezando en 1 y terminando en 100. Como máximo, 100 filas.
- Potencia mínima entre 0 y 1000, potencia máxima entre 1 y 1000, sin invertir. El límite supera los 255 del campo de potencia porque un multigolpe puede superarlo (potencia × golpes medios).
- El CSV admite comas o punto y coma, cabecera opcional y comentarios con `#`. Un CSV inválido se rechaza completo, indicando cada problema.

La tabla es independiente de los límites de nivel de los gimnasios: se consulta con el nivel definitivo de cada miembro del equipo, después de Level Caps, del escalado por cronología (versión 1 o 2) y del multiplicador de nivel. Dos Pokémon del mismo entrenador con niveles distintos pueden tener límites distintos.

## Clasificación de los movimientos

Se reutiliza la clasificación de «Escalar potencia según el nivel» (Level Up Moves) y su potencia efectiva. La potencia se lee de los datos efectivos del proyecto, con los balances CSV y las ediciones manuales ya aplicados.

| Clase | Potencia que se compara con la tabla |
| --- | --- |
| Ofensivo normal | Potencia del movimiento. |
| Multigolpe | Potencia × media de golpes (`(mín + máx) / 2`), igual que Level Up. |
| Estado | Sin límite de potencia. Siguen las reglas existentes (permitir estado, mínimo de ofensivos). |
| KO directo (Guillotina, Perforador, Fisura, Frío Polar) | Nunca permitido con la opción activada. |
| Daño fijo | Potencia equivalente documentada (tabla siguiente). |
| Reflejo de daño | Potencia equivalente documentada. |
| Potencia variable | Potencia equivalente documentada (caso fuerte, no el medio). |
| Ofensivo con potencia 0 o 1 que no figura en ninguna lista | Nunca permitido: no se puede representar. |

Potencias equivalentes (política conservadora; no se simula el combate):

| Movimiento | Equivalente | Motivo |
| --- | --- | --- |
| Bomba Sónica | 70 | 20 PS fijos: mucho al principio. |
| Furia Dragón | 110 | 40 PS fijos: debilita a casi cualquier Pokémon de nivel bajo. |
| Sísmico, Tinieblas, Psicoonda | 80 | Daño igual o proporcional al nivel. |
| Superdiente, Furia Natural | 100 | Mitad de los PS del objetivo. |
| Esfuerzo, Sacrificio | 150 | Dependen de los PS. |
| Contraataque, Manto Espejo, Repr. Metal | 120 | Devuelven el daño recibido. |
| Venganza | 100 | |
| Patada Baja, Hierba Lazo, Cuerpo Pesado, Golpe Calor | 120 | Peso. |
| Giro Bola, Bola Voltio | 150 | Velocidad. |
| Retribución, Frustración | 102 | Amistad máxima. |
| Azote, Inversión, Castigo, As Oculto | 200 | |
| Agarrón, Estrujón | 120 | PS del objetivo. |
| Poder Reserva, Chulería | 120 | Equivale a +2 en dos estadísticas. |
| Magnitud | 150 | |
| Presente | 120 | |
| Don Natural | 100 | |
| Lanzamiento | 130 | Bola Férrea. |
| Paliza | 100 | |
| Escupir | 300 | Tres Reservas; solo una tabla personalizada lo permite. |

Los movimientos con condición en combate (Fachada, Golpe Bajo, Rayo Solar, etc.) usan su potencia base. Metrónomo, Ayuda y similares son movimientos de estado.

## Integración con el motor de entrenadores

El filtro se aplica al **elegir candidatos**, no solo al final. Los motores Gen6 y Gen7 de la aplicación y de LegacyBatch usan el mismo criterio (`pk3DS.Core/Randomizers/TrainerMovePower.cs`).

| Origen de movimientos | Con Progressive Move Power |
| --- | --- |
| Randomizar todos | Solo se sortean movimientos permitidos; se mantienen STAB, mínimo de ofensivos, exclusiones y sin duplicados. Los huecos que faltan para el mínimo de ofensivos se sortean entre ataques permitidos. |
| Solo por nivel (naturales) | Últimos cuatro movimientos permitidos aprendidos hasta el nivel. |
| Forzar ataques potentes | Los más potentes del learnset **dentro del rango**, nunca por encima. |
| Movimientos mejorados (Better Movesets) | Los candidatos fuera del rango no entran; elige los mejores dentro de él. MT/MO solo si la opción está activada. |
| Priorizar mejor estadística (StrongStat) y reglas por entrenador | Las sustituciones salen de los movimientos que la configuración permite y nunca superan el máximo. |
| Movimiento Z garantizado (Gen7) | El movimiento que lleva el cristal también está dentro del rango. |
| Metrónomo | Sin cambios; no se filtra. |
| Conservar movimientos originales | Sin cambios; no se filtra. |

Conjuntos de alternativas permitidos por la configuración: con Better Movesets, su conjunto (nivel hasta el actual y, si procede, MT/MO); con «Forzar ataques potentes», el learnset completo; con movimientos naturales, el learnset hasta el nivel; con movimientos aleatorios o reglas sobre los originales, cualquier movimiento no excluido. Con movimientos naturales nunca se introducen movimientos que no pueda aprender por nivel.

### Configuraciones contradictorias

- Potencia mínima de una regla por encima del máximo del nivel: **prevalece la tabla**. El mínimo baja al máximo de ese nivel y se informa del conflicto.
- «Forzar ataques potentes» y Better Movesets no superan el máximo: eligen lo más fuerte dentro del rango.
- Los niveles relajados de las reglas (sin mínimo de potencia o sin categoría) nunca relajan el rango de Progressive Move Power.

### Validación final

Antes de Smart Items (y en Gen7 antes del cristal Z y después de sanear movimientos prohibidos) se comprueba cada moveset generado:

1. Un movimiento fuera del rango se sustituye por el ofensivo permitido más potente del conjunto de alternativas, sin duplicados y respetando las exclusiones y la regla del entrenador. Si no hay alternativa, se retira.
2. Se garantiza al menos un movimiento ofensivo, y el mínimo de ofensivos configurado, cuando exista una alternativa válida.
3. El máximo de la tabla nunca se supera. Si ningún ataque cabe en el rango, el moveset usa los movimientos de estado que la configuración permite (del mismo conjunto de alternativas, sin duplicados) y se informa como «sin el mínimo de ofensivos».
4. Si tampoco hay movimientos de estado permitidos y el moveset quedaría vacío, es un **conflicto bloqueante**: la aleatorización de entrenadores se detiene sin aplicar nada (vista previa, historial, Global Template y Batch fallan con el mensaje), y se indica cada entrenador y Pokémon afectado para que ajustes la tabla o los movimientos permitidos.
5. Un moveset ya válido se conserva exactamente. La validación no extrae números aleatorios.

### Garantizar al menos un movimiento ofensivo

Opción subordinada a Progressive Move Power (`GlobalMoves.MovePowerGuarantee`; en el template, `MovePower.GuaranteeOffensive`). Desactivada por defecto y ausente del JSON mientras está apagada: los templates, recetas e historiales anteriores conservan su contenido y su significado.

Con la opción activada, la validación final busca primero ataques válidos en el conjunto natural o configurado. Solo si el Pokémon sigue sin ningún movimiento ofensivo se le asigna **excepcionalmente un ataque ajeno a ese conjunto**:

- Candidatos: ataques de cualquier movimiento del juego que estén dentro del rango de potencia del nivel, respeten las exclusiones obligatorias y las reglas aplicables del entrenador y no estén ya en el moveset. Se excluyen los que dejan fuera de combate al usuario o dependen de condiciones que el Pokémon no cumplirá (Explosión, Sorpresa, Come Sueños, Puño Certero…; `TrainerMovePowerPolicy.UnreliableEmergencyMoves`).
- Prioridad: STAB con la categoría de su mejor estadística (si StrongStat está activo), STAB, categoría de la mejor estadística y cualquiera; dentro del mejor grupo se elige con el generador aleatorio del motor.
- Nunca supera la potencia máxima. Si no existe ningún candidato válido, se bloquea la aleatorización con un diagnóstico por Pokémon.
- Se registra cuántos Pokémon la necesitaron (`EmergencyAttacks`, en el informe).
- Metrónomo y los movimientos originales conservados siguen siendo excepciones: no se tocan.

### Diagnósticos

La vista previa muestra un resumen: Pokémon comprobados, movimientos sustituidos y retirados, conjuntos sin el mínimo de ofensivos, Pokémon sin ningún moveset válido (aleatorización bloqueada), conflictos con reglas y Pokémon conservados sin filtrar (Metrónomo y movimientos originales). El historial lo guarda en `MovePowerReport` y el motor original lo muestra como aviso.

## Persistencia

- La configuración de entrenadores (`TrainerRandomizerTemplate`) guarda el nodo `MovePower` con `Enabled` y `Ranges`. Desactivada con la tabla inicial, no se guarda: la configuración y su JSON quedan como antes.
- Historial, receta (`editor-action` con el template incorporado), perfiles compartibles, Global Template (sección `Trainer`) y Batch usan ese nodo. LegacyBatch lo lee y valida igual que la aplicación.
- Los controles registrados antes de la opción no tienen la casilla (`GlobalMoves.MovePower`): se reproducen con ella desactivada.
- Con la opción desactivada, los resultados y la secuencia aleatoria son exactamente los anteriores (comprobado contra el código previo en X/Y, Rubí Omega/Zafiro Alfa, Sol/Luna y Ultra Sol/Ultra Luna).
- No cambia la deuda técnica conocida del historial combinado con un Global Template cargado.

## Pruebas

`--trainer-move-power-only` (en CI) comprueba en memoria, con tablas sintéticas de los cuatro juegos: tabla, CSV y validación; clasificación de movimientos especiales; nivel 16 con máximo 65 (sin V de Fuego ni Terremoto); multigolpe; balances; Better Movesets, StrongStat y «Forzar ataques potentes»; configuraciones contradictorias y conjuntos insuficientes; nivel final de cada miembro; Metrónomo y movimientos originales; conflicto bloqueante sin superar el máximo (los cuatro motores lo comprueban después de generar y antes de terminar, y LegacyBatch restaura los datos); resultados con la opción desactivada fijados contra el código anterior; historial, receta, recetas antiguas, Global Template y template de LegacyBatch; equivalencia aplicación/LegacyBatch y Gen6/Gen7, y orden de llamadas (validación final antes de Smart Items).

`--trainer-move-power-reference` imprime las huellas de esos escenarios con la opción desactivada; sirve para regenerar la referencia.

Sin ROM real ni prueba en juego.
