# Mecánicas por juego

Qué cambia cada mecánica, en qué juegos está, dónde vive su código y qué límites tiene. Todas se abren desde «Mecánicas», cada una en su propia página; se registran en el historial y viajan en los perfiles.

**Estado:** comprobado con copias de archivos reales y con emulación de cada rutina. Salvo lo que indique su documento propio, no se ha probado en el juego.

## Cuadro

| Mecánica | X/Y | OR/AS | Sol/Luna | US/UL | DS 4.ª | DS 5.ª | Espada/Escudo | BDSP |
|---|---|---|---|---|---|---|---|---|
| Tope de nivel del jugador | Sí | Sí | Sí | Sí | Sí | Sí | Sí | Sí |
| Multiplicador de experiencia | Sí | Sí | Sí | Sí | Sí | Sí | Sí | Sí |
| Sin mochila contra entrenadores | Sí | Sí | Sí | Sí | Sí | Sí | Sí | Sí |
| Obediencia de los intercambiados | Sí | Sí | Sí | Sí | Sí | Sí | Sí | Sí |
| Objetos persistentes | Sí | Sí | Sí | Sí | Sí | Sí | Sí | Sí |
| Repelente, caramelo y cura infinitos | Sí | Sí | Sí | Sí | Sí | Sí | Sí | Sí |
| Varios Caramelos Raros seguidos | Sí | Sí | Sí | Sí | Sí | De serie | — | — |
| Compra única | Sí | Sí | Sí | Sí | Sí | Sí | Sí | Sí |
| Objetos por medallas | Sí | Sí | Sí | Sí | Sí | Sí | Sí | Sí |
| Cambiar la naturaleza | Menta | Menta | Menta | Menta | Menta | Enfermera | De serie | De serie |
| Recordar movimientos | Sí | Sí | Sí | Sí | Sí | Sí | De serie | Sí |
| Cambiar el mote | Sí | Sí | Sí | Sí | Sí | Sí | De serie | Sí |
| Centro Pokémon sin esperas | Sí | Sí | Sí | Sí | Sí | Sí | Sí | Sí |
| Texto instantáneo | Sí | Sí | Sí | Sí | Sí | No | Sí | Sí |
| Combates más rápidos | Sí | Sí | Sí | Sí | Barras | Barras | Sí | Sí |
| Quitar el afecto | Sí | Sí | Sí | Sí | — | — | Sí | Sí |
| Habilidad nueva sin decir | Sí | Sí | Sí | Sí | — | — | De serie | De serie |
| Intercambios sin decir el Pokémon | Sí | Sí | Sí | Sí | Sí | Sí | Sí | Sí |
| Varios equipos por jefe | Sí | Sí | Sí | Sí | Sí | Sí | Sí | Sí |
| Probabilidad de shiny | Sí | Sí | Sí | Sí | Sí | Salvajes | Sí | Sí |

«No» en la quinta generación: el texto, las MT y los movimientos de MO están en el ARM9 firmado, que no se modifica. «DS 4.ª» son Diamante, Platino y HeartGold: el código solo se aplica a los ejecutables medidos.

## Obediencia de los intercambiados

Un Pokémon de otro entrenador deja de hacer caso por encima de cierto nivel según las medallas (o las pruebas, en la séptima generación). Con topes de nivel propios ese límite estorba: la mecánica lo quita a cualquier nivel. Solo cambia la comprobación del combate; el Pokémon sigue siendo de intercambio (gana más experiencia y no cambia de mote donde el juego no lo permite).

| Juego | Cambio | Opción |
|---|---|---|
| X/Y y OR/AS | Módulo de combate: «¿8 medallas?» pasa a «¿0 medallas?», un byte (`0x1CC70` y `0x1D7E8`) | `TradesObey` de `patch.code-tweaks` |
| Sol/Luna y US/UL | Tabla de niveles, los seis a 100 (`Gen7Obedience.cs`) | `patch.gen7-adjustments`, tarjeta «Obediencia y formas Mega» |
| DS 4.ª y 5.ª | Overlay de combate, el mismo byte, localizado por su firma; ni el ARM9 ni el tamaño cambian | `SwitchChanges`: `TradesObey` |
| Espada/Escudo | La función que decide si puede desobedecer responde siempre que no (`0x8A1FD0`) | `TradesObey` de `nx.runtime.code-tweaks` |
| BDSP | Igual (`isSabotageEnable`) | `SwitchChanges`: `TradesObey` |

Se activa y se retira como las demás; en DS se retira deshaciendo la operación.

## Habilidad e intercambio sorpresa

Solo cambian textos, en todos los idiomas del juego (`pk3DS.Core/SecretNames.cs`). El Pokémon recibido aparece como «Pokémon» y el pedido se sigue nombrando; se ajustan artículos, elisiones y partículas.

| Juego | Cápsula Habilidad | Intercambios |
|---|---|---|
| 3DS | `SecretAbility` de `patch.code-tweaks`; se pone y se quita | `SecretTrades` de `patch.code-tweaks`; se retira deshaciendo |
| DS 4.ª y 5.ª | No existe la cápsula | `SwitchChanges`: `SecretTrades`; se retira deshaciendo |
| Espada/Escudo | El juego ya pregunta sin decir la habilidad, también con el Parche | `SecretTrades` de `nx.runtime.code-tweaks`; al quitarlo vuelven las líneas que nadie editó después |
| BDSP | Igual | `SwitchChanges`: `SecretTrades`; editar después un intercambio lo conserva |

Límites: después de cambiar la habilidad, el juego la dice como siempre. En US/UL el intercambio de Phantump sigue diciendo que es el mismo Pokémon, y en SM el de Poliwhirl menciona sus evoluciones. En HeartGold los intercambios de Rapidash, Steelix, Shuckle y Spearow no tienen diálogo localizado que los nombre.

## 3DS

### Mecánicas de código (`patch.code-tweaks`)

Motor `pk3DS.Core/Modding/Research/CodeTweaks3ds.cs`, servicio `GameCodeTweaksService` y páginas `CodeTweaksView`. Una sola operación guarda el estado completo; quitar una mecánica devuelve los bytes del juego.

- **Texto instantáneo:** la velocidad «rápida» escribe el mensaje entero. Las otras dos no cambian.
- **Combates más rápidos:** barras unas cuatro veces más rápidas y espera del mensaje de 24 a 12 fotogramas. Animaciones de ataques y menús, igual.
- **Objetos infinitos:** hace falta tener al menos uno; venderlo o tirarlo sí lo quita, y en combate las curas se gastan.
- **Experiencia:** 10–600 % en la sexta generación y 10–400 % en la séptima.
- **Centro rápido:** la pregunta y la despedida siguen. Se pierde el primer aviso de Pokérus.
- **Motes y recordador:** mantener R (mote) o L (recordador) al hablar con la enfermera abre el servicio del propio juego, con sus condiciones: Escama Corazón, y sin mote nuevo para los intercambiados.
- **Compra única en X/Y y OR/AS:** tiendas especiales que cobran dinero. Usa variables de evento que el juego no utiliza; conviene partida nueva y no cambiar después el orden de las tiendas (primeros 29 productos en X/Y y 33 en OR/AS). En la séptima generación está en el editor de tiendas: [COMPRAS_UNICAS_TIENDAS_ESPECIALES.md](COMPRAS_UNICAS_TIENDAS_ESPECIALES.md).

### Otras

- **Topes de nivel:** diez puntos en OR/AS (medallas, Alto Mando y Máximo) y diecinueve en Sol/Luna, editables. En OR/AS no hay tope después del Salón de la Fama.
- **Caramelos Raros:** también Zafiro Alfa, X/Y y Sol/Luna. En X/Y la evolución se comprueba después del último. Un perfil solo vale para el juego, o la pareja, en que se grabó.
- **Mentas:** también OR/AS y Sol/Luna. En Sol/Luna no se reparten con el botón de las 21 mentas, pero sí con los objetos por medallas.
- **Recordador de Sol/Luna:** sustituye la bebida de la cafetería.
- **Objetos por medallas:** solo añade al mostrador principal. Nueve etapas por medallas en la sexta generación y ocho por pruebas en la séptima. Para retirarlos, deshacer o editar Tiendas.

## Nintendo DS

Claves de `NdsTweakOptions`; motor `NdsTweaks`.

### Cuarta generación

Código en `native/nds/gen4-mechanics`; el bloque se añade al final de la primera sección que carga el ARM9 (`Gen4Code.cs`). Una ROM ya exportada con estas mecánicas no las admite otra vez.

- Repelente, caramelo y cura infinitos, recordador, mote y menta son objetos nuevos. Los objetos clave aparecen al abrir la mochila desde el menú.
- La menta se vende por medallas (3000 ₽). En estos juegos la naturaleza sale del PID, así que lo cambia: se conservan sexo, habilidad y si es shiny, pero pueden variar las manchas de Spinda y la evolución de Wurmple.
- Varios caramelos: mantener R tras usar uno.
- Topes de HeartGold: ocho líderes de Johto y la Liga.

### Quinta generación

El ARM9 no cambia y los overlays no crecen: cada rutina se escribe en el sitio de la del juego (`native/nds/gen5-battle`, `gen5-teams`, `gen5-single-purchase`).

- **Combates** (`Gen5Battle.cs`): experiencia, topes, mochila, objetos persistentes, objetos infinitos y shiny. El shiny vale para salvajes y Pokémon de la historia, no para regalos, huevos ni entrenadores.
- **Enfermera** (`Gen5NurseMenu.cs`): al responder que no, ofrece recordar un movimiento, cambiar el mote o cambiar la naturaleza (3000 ₽). Abre las pantallas del juego. La naturaleza es un dato propio del Pokémon y el resto no cambia. Las opciones pueden añadirse en pasos distintos.
- **Objetos por medallas:** el mostrador solo cambia con 1, 3, 5, 7 y 8 medallas.
- **Compra única:** segundo mostrador de los Centros y tiendas especiales con dinero. Hasta 15 objetos sin límite en Negro/Blanco y 7 en Negro 2/Blanco 2.
- **Equipos:** en Negro 2/Blanco 2 hay un máximo de equipos nuevos; la aplicación avisa si no caben.
- Blanco y Negro 2 se aceptan solo si su código coincide con el medido.

### Guardado de una ROM con archivos que crecen

`NdsRom.Save` deja cada archivo en su sitio si cabe. Si no, lo lleva al espacio libre tras los datos. Si tampoco cabe, lo deja crecer y adelanta los siguientes, alineados a 0x200, hasta que uno pequeño pasa al espacio libre. Nunca se invade una zona que no sea de archivos, y si no hay forma se rechaza antes de escribir.

## Espada y Escudo

Motor `pk3DS.Core/NX/SwordShieldCodeTweaks.cs` (`nx.runtime.code-tweaks`): objetos infinitos, objetos persistentes, texto y combates, y Centro rápido, en el mismo IPS de `exefs` que el resto. Compra única en `SwordShieldSinglePurchase` y equipos en `SwordShieldTeams`.

- Los Caramelos Exp. sí se gastan. Torre, combates entre jugadores e incursiones no cambian.
- La marca de compra única es por objeto y la comparten todas las tiendas.
- Objetos por medallas: solo datos, hasta 77 productos en el mostrador.

## Diamante Brillante y Perla Reluciente

Ver [SWITCH_DIAMANTE_BRILLANTE_PERLA_RELUCIENTE.md](SWITCH_DIAMANTE_BRILLANTE_PERLA_RELUCIENTE.md). El texto instantáneo (`InstantText`) también vale solo para la velocidad «rápida».

## Varios equipos por jefe

Opción al randomizar entrenadores: líderes, rivales y jefes reciben de dos a cuatro equipos y el juego sortea uno en cada combate. Exige especies al azar. Clase, combate doble, IA, objetos y dinero son los mismos en todos. Cada equipo nuevo se edita a mano como «equipo n», y randomizar otra vez al entrenador cambia todos.

En 3DS el primer equipo es idéntico al de la misma semilla sin la opción; los demás usan la semilla `trainer-team/{semilla}/{n}`. El Batch antiguo lo rechaza; con perfiles funciona.

## Movimientos de las preevoluciones

Opción de Level Up: los evolucionados reciben los movimientos de sus preevoluciones, solo para el recordador. Ni se ofrecen al subir de nivel ni los llevan los salvajes o entrenadores.

- Con «Respetar nivel de preevolución» (marcada por defecto), el recordador ofrece cada uno desde el nivel en que lo aprende la preevolución. En el editor salen como «Recordar 30», y escribirlo así en la columna Nivel crea uno.
- Sin la casilla el recordador los ofrece todos desde el principio (nivel 2; 4 en la cuarta generación).
- Al randomizar los movimientos con esto activo, el motor los quita, randomiza los propios y añade los de las listas nuevas con la misma opción. Los perfiles lo repiten igual. El modo Metrónomo no deja ninguno.
- Volver a pulsar el botón los recalcula: sirve para cambiar de opción o después de cambiar las evoluciones. Las filas «Recordar» escritas a mano también se recalculan.

El nivel se guarda por encima de 100 (`0x100` más el nivel; en la cuarta generación, que solo tiene siete bits, 100 más la cuarta parte redondeada hacia arriba, así que puede salir hasta tres niveles después) y un cambio pequeño en el programa hace que el recordador lea el nivel real. El cambio va solo con los datos que lo necesitan: `code.bin` en 3DS, el ARM9 en la cuarta generación, un overlay en la quinta y un parche IPS en Switch. Se busca por sus instrucciones; si no son las del juego, con la casilla la operación se rechaza y sin ella (3DS y DS) se añaden como filas normales al nivel 1, que una randomización posterior no distingue. En Sol/Luna y Ultrasol/Ultraluna el recordador del juego enseña toda la lista sin mirar el nivel: los movimientos propios siguen igual y solo los de las preevoluciones lo respetan.

Máximos por especie: 25 en X/Y y OR/AS, 27 en la séptima generación, la lista más larga del juego en DS, 64 en Espada/Escudo y 100 en BDSP. Si no caben todos, se conserva la lista propia y se avisa.

## Comprobaciones

`--mechanics3ds-real`, `--nds-own-code-real`, `--swsh-data-real … runtime`, `--swsh-data-real … teams` y `--bdsp-probe` trabajan sobre copias de archivos reales; ver [RUNNER_PRUEBAS.md](RUNNER_PRUEBAS.md).
